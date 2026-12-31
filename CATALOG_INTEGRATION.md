# Product catalog integration

Cortex connects one REST API or JSON feed per organization. It imports a searchable PostgreSQL snapshot and can ask the merchant for current prices and inventory. The API runs its own background worker. No separate queue or worker deployment is needed.

- [Test a local store in Scalar](#test-a-local-store-in-scalar)
- [Connect a merchant](#connect-a-merchant)
- [Map products and variants](#map-products-and-variants)
- [Call the API](#call-the-api)
- [Product recommendations](#product-recommendations)
- [Website recommendations](#website-recommendations)
- [Understand synchronization](#understand-synchronization)
- [Deploy and protect credentials](#deploy-and-protect-credentials)

## Test a local store in Scalar

Use the .NET 10 SDK, EF CLI, a local PostgreSQL database with pgvector, and a local Cortex account with an Owner or Admin membership. Follow [Getting started](README.md#getting-started) for the usual API settings. Run both applications on the host so `localhost` resolves to the same machine. The simulator uses the ASP.NET Core development certificate. Check it with `dotnet dev-certs https --check --trust`. If needed, run `dotnet dev-certs https --trust` and review the operating system prompt.

1. Start PostgreSQL. For the bundled Compose database run `docker compose up -d postgres`. In the API terminal set `ConnectionStrings__DefaultConnection` to the **local** database. Compose exposes port 5433. The EF tooling also reads API user secrets, so check your target before migrating.
2. Run the simulator from the repository root in a separate terminal.

```powershell
dotnet run --project test/Cortex.MerchantSimulator
```

3. In the API terminal apply the migration, explicitly enable the simulator and start the API. Replace the example connection string with the credentials for your local database.

```powershell
$env:ConnectionStrings__DefaultConnection = 'Host=localhost;Port=5433;Database=cortex;Username=cortex;Password=<local-password>'
dotnet ef database update --project src/Cortex.Infrastructure
$env:Catalog__EnableDevelopmentSimulator = 'true'
dotnet run --project src/Cortex.Api --launch-profile http
```

4. Open [Scalar](http://localhost:5203/scalar/v1). Sign in with `POST /api/auth/login`, use the returned access token under **Bearer**, and copy an organization ID from `GET /api/organizations`. Use the **Catalog integration** and **Catalog products** groups. All routes below start with `/api/organizations/{organizationId}/catalog`.
5. Call `POST /integration/test` with the following body. Look for `products[0].name` and `products[0].variants[0].color` in `fieldPaths`. The credential below belongs only to the simulator.

```json
{
  "baseUrl": "https://localhost:7249",
  "productsPath": "/products",
  "authentication": { "type": "ApiKey", "headerName": "X-API-Key", "value": "simulator-read-only" }
}
```

6. Paste [integration.example.json](test/Cortex.MerchantSimulator/integration.example.json) into `POST /integration/preview`. It deliberately requests one item per page. Check the running shoes at **$120** and an empty `errors` array. Use the same body in `POST /integration`. Check `GET /sync/status` until the initial run has `status: "Completed"` and `imported: 2`. `POST /sync` can also start a manual refresh.
7. Search with `GET /products?search=running+shoes&color=red&size=42&maxPrice=150&currency=USD&inStock=true`. Copy the product `id` and the variant `id` for `red-42`. Searching for red and size 41 should give zero results.
8. In [the simulator settings](test/Cortex.MerchantSimulator/appsettings.Development.json), change the first product's `Price` from 120 to 95. Change `Stock` on the product and its red variant from 8 to 3. Save the file. The simulator reloads it automatically.
9. Call `GET /products/{id}/live` or `POST /products/verify` with the IDs from step 7. Expect **$95**, stock **3**, `freshness: "live"` and a UTC `verifiedAt`. Try `GET /products/live-search?search=shoes&color=red&maxPrice=100`. The stored product still costs $120.
10. Call `POST /sync`, wait for the operation to complete, and confirm `GET /products/{id}` now returns $95.
11. Stop the simulator or set `Merchant.Offline` to `true`. Repeat the live lookup. Expect **$95**, `freshness: "stale"` and a null `verifiedAt`. A failed sync must leave the stored product available for local search.
12. Restore the sample settings. To remove the test data, disconnect the test integration with `DELETE /integration`. Unset `Catalog__EnableDevelopmentSimulator` before using a real merchant.

The simulator binds to IPv4 loopback on port 7249, requires Development and is excluded from publishing. The API permits only `https://localhost:7249` as a local exception, only in Development with the explicit flag. It pins that destination to loopback and still verifies TLS. To exercise other authentication modes, change `Merchant.Authentication` to `None` or `Bearer` and adjust the request. `GET /feed.json` serves the same products as a root array.

## Connect a merchant

**Use a read-only API key or bearer token.** Grant only access to product, price and inventory reads. Cortex sends HTTPS GET requests and cannot establish what other permissions a merchant has granted to a credential. Put the secret only in `authentication.value`. Keep it out of URLs, mappings, query parameters, logs and screenshots.

A connection test needs just the origin and collection path, plus authentication and pagination if required. Preview, create and update take the full configuration. This example uses a page-based API with nested variant data.

```json
{
  "name": "Shoe store",
  "sourceType": "RestApi",
  "baseUrl": "https://shop.example",
  "productsPath": "/products",
  "productDetailPath": "/products/{id}",
  "authentication": { "type": "ApiKey", "headerName": "X-API-Key", "value": "<read-only-key>" },
  "pagination": {
    "type": "Page", "pageParameter": "page", "pageSizeParameter": "limit",
    "pageSize": 100, "firstPage": 1
  },
  "queryParameters": {
    "search": "search", "category": "category", "brand": "brand",
    "minPrice": "min_price", "maxPrice": "max_price",
    "currency": "currency", "inStock": "in_stock",
    "attributes": { "color": "colour", "size": "size" }
  },
  "mapping": {
    "itemsPath": "products",
    "detailPath": "product",
    "externalId": "id",
    "name": "name",
    "description": "description",
    "price": "price",
    "defaultCurrency": "USD",
    "imageUrl": "images[0].url",
    "productUrl": "url",
    "category": "category",
    "brand": "brand",
    "stockQuantity": "stock",
    "attributes": { "material": "fabric" },
    "variantsPath": "variants",
    "variant": {
      "externalId": "id", "sku": "sku", "price": "price", "stockQuantity": "stock",
      "attributes": { "color": "color", "size": "size" }
    }
  },
  "syncIntervalMinutes": 30,
  "isEnabled": true
}
```

A public cursor-based API can use a different product identifier and a Boolean inventory field. Its collection response might be `{"data":{"items":[...],"next":"opaque-cursor"}}`. The final page must include `"next": null` or an empty string.

```json
{
  "name": "Public store",
  "sourceType": "RestApi",
  "baseUrl": "https://public.example",
  "productsPath": "/items",
  "authentication": { "type": "None" },
  "pagination": {
    "type": "Cursor", "cursorParameter": "cursor",
    "nextCursorPath": "data.next", "pageSizeParameter": "limit", "pageSize": 100
  },
  "queryParameters": { "search": "q" },
  "mapping": {
    "itemsPath": "data.items", "externalId": "sku", "name": "title",
    "productUrl": "link", "price": "pricing.amount", "currency": "pricing.currency",
    "isAvailable": "inventory.available"
  }
}
```

For an unpaginated feed with a root array, omit `itemsPath` and `pagination`. A bearer value contains only the token. Cortex supplies the `Bearer` prefix.

```json
{
  "name": "Nightly export",
  "sourceType": "JsonFeed",
  "baseUrl": "https://feed.example",
  "productsPath": "/catalog.json",
  "authentication": { "type": "Bearer", "value": "<read-only-token>" },
  "mapping": {
    "externalId": "sku", "name": "title", "productUrl": "url",
    "price": "amount", "defaultCurrency": "EUR", "stockQuantity": "quantity"
  }
}
```

### Connection rules

- Supply a public HTTPS origin without a path, credentials, query or fragment. Paths start with one slash and use letters, digits, slashes and `._~-`. A detail path contains exactly one `{id}`. Cortex escapes the stored merchant ID and checks the resulting origin.
- For `ApiKey`, use `Api-Key`, `ApiKey`, or a custom `X-` header ending in `Key`, `Token`, `ApiKey`, `Auth` or `Secret`. Credentials contain 1–4096 printable ASCII characters without spaces. `None` clears authentication.
- On PUT, omit authentication or omit its value to reuse the existing credential for the same origin, authentication type and header. Switching an authenticated destination, type or header requires a replacement. Testing and previewing use only what is supplied in that request.
- Query parameter mappings are merchant parameter **names**. Use unique names of up to 64 ASCII letters, digits, underscores or hyphens, starting with a letter. Reserved authentication and request-control names are rejected. Values are encoded. Live search rejects filters the merchant configuration cannot express.
- `None` pagination reads one array. `Page` starts at 0 or 1 and ends on a short or empty page. Set `pageSize` to the size the merchant actually returns and `pageSizeParameter` to null for a fixed size. `Cursor` uses a relative JSON path from the response root. The first request omits the cursor. Each next value is encoded as data, never followed as a URL.

## Map products and variants

Paths are case-sensitive. Use dots for object properties and non-negative, zero-based indices for arrays. Paths such as `pricing.amount` and `images[0].url` work. Wildcards, scripts, recursive selectors and transformations are unsupported.

| Field | Meaning |
| --- | --- |
| `itemsPath` / `detailPath` | The collection array and single product object respectively. Omit the path or use an empty string for the root. |
| `entityType` | Optional catalog default for recommendations. Choose `Product`, `Course`, `Service`, `Accommodation`, `Restaurant`, `Membership`, `Article`, `Event`, `Person` or `Other`. This is a fixed value. For example, set `mapping.entityType` to `Course` for a course catalog. |
| `externalId`, `name`, `productUrl` | Required per product. Defaults are `id`, `name`, `url`. Use a unique, stable string or numeric ID and map an absolute HTTP or HTTPS product URL. If the feed omits URLs, set `productUrl` to a storefront path such as `/courses/{id}`. Cortex prepends the configured base origin and inserts the URL-encoded mapped product ID. |
| `price`, `currency`, `defaultCurrency` | Nonnegative number or invariant numeric string with up to four decimal places. Provide a three-letter currency or default. At least one usable product or variant offer is required. |
| `stockQuantity`, `isAvailable` | Map a nonnegative quantity or a Boolean flag. Zero quantity means unavailable. Missing inventory stays null. |
| `description`, `category`, `brand`, `imageUrl` | Optional. Missing values remain null. |
| `attributes` | Up to 20 name-to-path pairs per product or variant. Keys are normalized to lowercase. Values are compared as strings, including numeric sizes. |
| `variantsPath`, `variant` | Use the array relative to the product, then map fields relative to each variant. Each variant needs a stable ID unique within its parent. A missing variant price or currency can inherit from its product. Inventory is independent. |

When only `variantsPath` is given, the default relative keys are `id`, `sku`, `price`, `currency`, `stockQuantity` and `isAvailable`. A malformed variant rejects its parent product so the importer cannot silently replace a complete offer with a broken one.

## Call the API

All paths are relative to `/api/organizations/{organizationId}/catalog`. Sign in with a Cortex session cookie or access token. The merchant credential is separate from the Cortex access token. Owners and Admins have `CatalogManage`. All active members have `CatalogView`.

| Method and path | Successful result |
| --- | --- |
| `POST /integration/test` | 200 with a masked `sample`, bounded `fieldPaths` and `truncated`. The sample shows shape and placeholder values. |
| `POST /integration/preview` | 200 with `products` and `errors` for the first five records. Error fields include zero-based `index`, `field` and `message`. Index -1 denotes a collection or cursor error. |
| `POST /integration` | 201 with sanitized configuration. One integration per organization. |
| `GET /integration` | 200 with settings, `authentication.hasCredentials`, capabilities and last/next sync timestamps. |
| `PUT /integration` | 200 with the replacement configuration. Saving an enabled configuration queues a fresh import. |
| `DELETE /integration` | 204 after deleting the integration, products, variants and history. |
| `POST /sync` | 202 with operation `id`, trigger, status, timestamps and counters. Duplicate requests share a pending or running ID. |
| `GET /sync/status` | 200 with `isEnabled`, `lastSuccessfulSyncAt`, `nextSyncAt` and the latest run or null. |
| `GET /sync/history` | 200 with newest-first `items`, `page`, `pageSize`, `total`. |
| `GET /products` | 200 with a paged list of active products and active variants. All members. |
| `GET /products/{id}` | 200 with a stored product and its variants. All members. |
| `GET /products/{id}/live` | 200 with the merchant product or an explicitly stale stored fallback. |
| `POST /products/verify` | 200 with one result per input item, in input order. |
| `POST /products/recommendations` | 200 with ranked offers. Owner or Admin with a paid AI allowance. |
| `GET /products/live-search` | 200 with `items`, mapping `errors`, `nextPage` and `nextCursor`. |

### Local and live search

```http
GET /api/organizations/{organizationId}/catalog/products?search=running+shoes&category=Shoes&brand=Fern&color=red&size=42&minPrice=50&maxPrice=150&currency=USD&inStock=true&page=1&pageSize=20
```

Local search checks text against names, descriptions, external IDs, category, brand and variant SKUs. Category and brand are case-insensitive exact filters. Offer filters apply to one active variant when there are variants, otherwise to the product. A variant attribute overrides a product attribute of the same name. Attribute values are exact. Both `inStock=true` and `inStock=false` exclude unknown inventory. Include a currency with price bounds to avoid comparing different currencies. Cortex performs no currency conversion.

Pages start at 1 and default to 20 items, with a maximum of 100. Use `capabilities.liveSearch` to check for a configured search parameter and `capabilities.liveVerification` for a detail endpoint. Both flags are false while disabled. A feed without these endpoints still supports local discovery. Live search sends only configured parameters. Pass the returned page as `page` or cursor as `cursor`. A live hit has a null internal ID until matched to a stored record.

### Live verification

Send one to five Cortex product IDs, with an optional Cortex variant ID per item. The API resolves external IDs from the organization's active records and checks that the returned product and selected variant match. It shares a single detail call for variants of one product.

```json
{
  "items": [
    { "productId": "af6e3160-f154-4360-9aca-b59ae073fab0" },
    { "productId": "57228746-ea33-49ba-924f-4e55bf79dd2c", "variantId": "9fad55de-ef71-4937-8508-217b6b76a55e" }
  ]
}
```

Each result contains `productId`, `variantId`, `freshness`, `product`, `variant` and `error`. For a selected variant read the offer from `variant`. Timestamps are UTC.

| Freshness | Display behavior |
| --- | --- |
| `live` | Direct merchant response. The product includes `verifiedAt`. |
| `synced` | Stored snapshot within the current successful sync interval. See `lastSyncedAt`. |
| `stale` | Live lookup failed, the snapshot is overdue, the configuration changed, or the product lacks a current complete sync. Show a warning. |
| `unavailable` | No usable owned product or matching variant. No price is returned for that selection. |

Live operations leave the stored snapshot unchanged. Treat all merchant strings as untrusted text when rendering. A live check is a point-in-time observation and reserves no stock.

### Errors

Failures use the existing `application/problem+json` format. Check `detail`, optional `code`, and `errors` for invalid fields.

| HTTP | How to handle it |
| --- | --- |
| 400 | Correct configuration, mappings, query filters or credentials. `merchant_authentication_failed` means the merchant rejected the key or token. |
| 401 / 403 / 404 | Sign in, check role, or verify membership and the requested resource. Nonmembers receive 404. |
| 409 | Check for an existing, disabled or concurrently changed integration. `catalog_unsupported` identifies an unavailable live capability. |
| 429 | The merchant is rate limiting. The client observes `Retry-After` and avoids retrying before the delay expires. |
| 502 | The merchant could not be reached or returned malformed, oversized or incomplete data. |
| 503 | Check the credential protection key ring and certificate. |

## Product recommendations

The backend uses the AI service's intent classifier and recommendation API. A complete catalog sync queues indexing in PostgreSQL. The API runs the index worker automatically. The widget messages endpoint returns structured product previews alongside the plain-text answer.

### Deployment and verification

1. Deploy AI infrastructure with `POST /api/v1/intent/classify`, `POST /api/v1/recommendations/ingest`, `POST /api/v1/recommendations/query` and `POST /policy/stream`. Use persistent recommendation storage shared across AI instances. Keep these routes private. Set `Widget__AiBaseUrl` to the trusted service root, for example `http://localhost:8000` when both processes run on the host.
2. Apply `AddCatalogRecommendationIndexes` with `dotnet ef database update --project src/Cortex.Infrastructure` against the intended backend database before starting the updated API. The migration queues existing enabled catalogs with a successful sync under their current settings. No AI tables are managed by EF.
3. Connect a catalog or run `POST /sync` to rebuild an index. Check `GET /sync/status` for `recommendationsReady: true`. The flag indicates a published index for this configuration, including an empty catalog. It stays true while a replacement builds. If the AI store is reset, run a manual sync to repopulate it.
4. Sign in as an Owner or Admin on a paid plan. In Scalar, try the following request with the shoe simulator.

```http
POST /api/organizations/{organizationId}/catalog/products/recommendations
Content-Type: application/json

{"query":"Recommend running shoes under 150 USD","count":3}
```

The query accepts 1–1,000 characters. Count defaults to 3 and accepts 1–5. The response contains `items` in rank order and a `message` for no matches. Each offer carries the Cortex product ID, optional variant ID, name, price, currency, product and image URLs, availability, freshness and sync or verification timestamps. The backend resolves these fields from active, owned catalog records. When a detail endpoint is configured it verifies the products with the merchant and marks fallback data stale. Live prices can differ from the indexed prices used for ranking. Known unavailable offers are omitted.

5. Ask the same question in an allowed widget session. The backend classifies the question with recent history and sends product requests to the index. The widget shows up to three linked offers with prices and images when available. Policy questions keep their conversation history. With no enabled merchant catalog, the widget checks for an indexed website. During classifier outages it uses the document answer service.

Each successful preview or widget answer, including an empty match, consumes one AI answer. Failed generation refunds the reservation. Retrying a saved widget request ID replays the answer without charging again. HTTP 402 indicates a subscription or quota problem. A recommendation request returns HTTP 503 while its first index is pending or the ranking service is unavailable.

### Index behavior

The worker sends a server-selected tenant header and a separate `website_id` per index build. It sends only mapped catalog data and internal product IDs. Merchant credentials and connection settings stay in Cortex. It indexes one available offer per product, choosing the lowest price in the product currency when variants exist, or the first available variant currency if needed. Unknown inventory is allowed. Mapped variant attributes override product attributes. The AI service may merge duplicates and filter navigation labels.

For mixed catalogs, map the `entity_type` attribute to a source field. The selected variant's type takes precedence, followed by the product's type and then `mapping.entityType`. Without any of these, the exact pair `itemsPath: "courses"` and `detailPath: "course"` defaults to `course`. Other feeds default to `product`. The AI service calls accommodation `hotel`. A complete sync applies type changes and queues a new index. You can use **Sync now** to refresh an existing connection.

The worker polls every ten seconds. It loads batches of 200 products into a new index and publishes it after all batches succeed. Failed calls become eligible for retry after a three-minute lease. Failed or partial merchant syncs do not request a replacement. Unchanged scheduled syncs reuse the index. Configuration changes immediately stop queries against the old version. Superseded, disabled and disconnected indexes are cleared asynchronously with a scoped empty ingest and `prune_missing` enabled. Keep the worker running until cleanup completes.

## Website recommendations

Use the **Websites** group in Scalar to connect a public site without a merchant API. The AI deployment must support `/api/v1/websites`, `/api/v1/jobs`, `/documents`, intent classification and recommendation queries. The AI service owns the website index and job records. The backend supplies the authenticated organization ID and verifies site ownership before querying.

Routes below start at `/api/organizations/{organizationId}/websites`. All active members can read status. Owners and Admins can submit, refresh, cancel and preview. Ingestion and refresh require a paid subscription. A completed preview consumes one AI answer.

| Method and path | Use |
| --- | --- |
| `POST /ingest` | Send `{"url":"https://shop.example/"}` with your own public HTTPS URL. Omit credentials, query and fragment. HTTP 202 returns `websiteId`, `jobId` and `status`. |
| `GET` | List this organization's sites, URLs and states. |
| `GET /jobs/{jobId}` | Check the current job state. |
| `POST /jobs/{jobId}/cancel` | Request cancellation. |
| `GET /{websiteId}/status` | Check `recommendationsReady`, `policyReady` and indexed counts independently. |
| `POST /{websiteId}/refresh` | Start an incremental refresh. |
| `POST /{websiteId}/recommendations` | Send `{"query":"Recommend a beginner course","count":3}`. HTTP 409 means the site has no ready recommendation index. |

Website results contain ranked names, types, explanations, source and image links and prices when available. These are indexed observations. Only merchant catalogs support live price and inventory verification.

An enabled merchant catalog takes priority for widget recommendations. Otherwise the widget uses the organization's only website, or the website matching its allowed origin when several sites exist. Without a unique match it uses the policy answer service. Policy retrieval can draw on both uploaded documents and indexed website pages in the organization. Visitors cannot select an organization or website ID.

## Understand synchronization

An enabled connection atomically creates an initial `Pending` run. Manual requests wake the local worker. Scheduled imports run when `nextSyncAt` is due. Replicas claim a database lease using a short row lock and can recover an expired `Running` operation. No database transaction stays open while calling the merchant.

The worker downloads a bounded snapshot and publishes it in database batches within one transaction. It checks the integration version and lease before publishing. Editing or disabling settings invalidates earlier work. Disabling preserves local data for reading and stops scheduling and live calls.

- `Completed` advances the successful sync time. Missing products and variants become inactive. Reappearing identifiers reuse their existing Cortex IDs. A complete, explicitly empty array represents an empty catalog.
- `Partial` reports rejected records or interrupted pagination. After a full traversal, valid products can be refreshed while invalid records and omissions retain previous data. An interrupted download publishes no products.
- `Failed` preserves the previous snapshot. A missing collection or required cursor, an oversized first response or a failed connection cannot erase the catalog.

History reports `imported`, `updated`, `deactivated` and `rejected` product counts and a sanitized `errorSummary`. Re-importing unchanged products updates freshness without incrementing `updated`. A repeated cursor or product page, a configured limit, or a failed later request prevents removal of unseen products.

### Operating limits

The defaults live in [appsettings.json](src/Cortex.Api/appsettings.json) under `Catalog`. Use environment variables such as `Catalog__PollIntervalSeconds` to override them.

| Setting | Default |
| --- | ---: |
| `DefaultSyncIntervalMinutes` / `MinimumSyncIntervalMinutes` | 30 / 5 |
| `PollIntervalSeconds` / `LeaseSeconds` | 60 / 120 |
| `PageSize` / `BatchSize` | 100 / 100 |
| `MaxProductsPerRun` / `MaxPagesPerRun` | 10,000 / 200 |
| `MaxVariantsPerProduct` / `MaxVariantsPerRun` | 100 / 50,000 |
| `RequestTimeoutSeconds` / `TransientRetries` | 10 / 2 |
| `MaxResponseBytes` / `MaxRunBytes` | 8,388,608 / 67,108,864 |
| `VerificationConcurrency` | 2 |

A merchant page can request up to 1,000 records. Keep the lease long enough for one request and all retry delays. The worker renews it for each page. The HTTP client backs off on timeouts, connection failures, 429 and server errors. Long retry delays are honored without holding a worker asleep. The per-process cooldown is shared across calls for the same organization and merchant origin.

## Deploy and protect credentials

1. Point the EF design-time connection at the intended database. Apply `AddProductCatalogIntegration` before starting updated API replicas. It adds four tables and their indexes, including one active operation per integration. The API does not migrate databases on startup.
2. Mount a writable, persistent, shared key directory and a read-only RSA certificate with its private key in PKCS#12 format on every replica. Restrict access to the application identity. Use the same directory, certificate and application name across replicas of one environment. Keep different environments separate.
3. Inject these settings through the deployment secret store. Paths must resolve **inside** each running instance.

```text
Catalog__Protection__KeyDirectory=/var/lib/cortex/keys
Catalog__Protection__CertificatePath=/run/secrets/catalog-protection.pfx
Catalog__Protection__CertificatePassword=<from-secret-store>
```

4. Verify a credential written on one replica can be used after restart on another. Back up both the ring and certificate securely. Retain access to the original private key while older protected data is in use. Losing either may require re-entering merchant credentials.

ASP.NET Core Data Protection encrypts credentials with a catalog-specific purpose bound to organization and origin. The certificate protects persisted key material. Supplying only one of the two paths fails startup. Outside Development, omitting both leaves public catalogs usable and makes authenticated credential operations fail closed. Development uses the local ASP.NET Core key ring when the two settings are absent. See [Microsoft's Data Protection configuration guidance](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/configuration/overview?view=aspnetcore-10.0).

Only HTTPS GET is used. The transport disables redirects, cookies and proxies, validates every resolved IPv4 and IPv6 address at connection time and opens the socket to a validated address. Apply network egress rules as an additional safeguard. See [OWASP SSRF prevention](https://cheatsheetseries.owasp.org/cheatsheets/Server_Side_Request_Forgery_Prevention_Cheat_Sheet.html) and the IANA registries for [IPv4](https://www.iana.org/assignments/iana-ipv4-special-registry/iana-ipv4-special-registry.xhtml) and [IPv6](https://www.iana.org/assignments/iana-ipv6-special-registry/iana-ipv6-special-registry.xhtml).

## Automated verification

Run `dotnet test Cortex.slnx --configuration Release`. The tests use mocked merchant HTTP handlers and PostgreSQL with pgvector. By default PostgreSQL runs in Testcontainers. For an existing disposable test cluster, set `CORTEX_TEMP_PG_PASSWORD` to its local `postgres` password. This opt-in test path connects only to `127.0.0.1:47319`, creates randomly named test databases and removes them after the tests. It never reads the application database connection.
