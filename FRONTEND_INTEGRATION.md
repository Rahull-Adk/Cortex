# Frontend local integration

## Start the backend

From the repository root, copy `.env.example` to `.env`, fill in the values, then run:

```sh
docker compose up --build
```

The API listens at `http://localhost:5203`. Compose includes PostgreSQL with pgvector. Use `Host=postgres;Port=5432` inside Compose and `Host=localhost;Port=5433` for migrations from the host. Apply the EF Core migrations before starting the API.

For PostgreSQL running on the same computer, set `Host=host.docker.internal` in `ConnectionStrings__DefaultConnection`. Keep the database name and credentials the same as the database they created. The API container uses this connection string to connect to the host database.

To create the local database and apply migrations from the repository root, install the .NET 10 SDK and EF CLI (`dotnet tool install --global dotnet-ef --version 10.0.14`), set the connection string environment variable for the shell, then run:

```sh
dotnet ef database update --project src/Cortex.Infrastructure/Cortex.Infrastructure.csproj --startup-project src/Cortex.Infrastructure/Cortex.Infrastructure.csproj
```

For a separate PostgreSQL installation, use its own host and port when running migrations. For example, in PowerShell set `$env:ConnectionStrings__DefaultConnection="Host=localhost;Port=5432;Database=<database>;Username=<user>;Password=<password>"`. In bash use `export ConnectionStrings__DefaultConnection='Host=localhost;Port=5432;Database=<database>;Username=<user>;Password=<password>'`.

Required local configuration:

- `GOOGLE_CLIENT_ID`: OAuth client ID shared by the Google provider in NextAuth and the API audience check.
- `JWT_SECRET`: random secret of at least 32 characters for local development.
- Brevo sender credentials: used by registration and email verification.
- `FRONTEND_BASE_URL`: frontend origin, normally `http://localhost:3000`.

Do not commit `.env` or share production credentials. Each developer should use local development credentials.

## Google sign-in handoff

1. Configure NextAuth's Google provider with the same Google OAuth client ID in `.env` as `GOOGLE_CLIENT_ID`.
2. In Google Cloud Console, add `http://localhost:3000` as an authorized JavaScript origin and `http://localhost:3000/api/auth/callback/google` as an authorized redirect URI.
3. After NextAuth completes Google sign-in, obtain the provider's Google ID token (`account.id_token`). Do not use the NextAuth session token or send user profile fields as proof of identity.
4. Exchange the ID token with the Cortex API:

```http
POST http://localhost:5203/api/auth/google-session
Content-Type: application/json

{"idToken":"<Google ID token>"}
```

5. On success, Cortex responds with `accessToken`, `accessTokenExpiresAt`, `refreshToken`, `refreshTokenExpiresAt` (UTC), and `user`, and also sets `cortex_access_token` and `cortex_refresh_token` HttpOnly cookies. The JSON tokens are temporarily retained for integration testing.
6. For browser requests directly to the API, set `credentials: "include"`. CORS is configured for the exact `FRONTEND_BASE_URL` origin and allows credentials. The API reads the access token from the cookie when no bearer token is supplied.

The Google ID token must be sent to the backend over HTTPS outside local development. Keep it short-lived and do not log it. For NextAuth server-side callbacks, ensure the ID token is kept server-side rather than exposed in the public session object.

## Error format

Every error response, including 500, has the same `application/problem+json` body. Branch on the HTTP status, show `detail` to the user, and map `errors` onto form fields (the keys are camelCase).

```json
// 409
{ "title": "Conflict", "status": 409, "detail": "This email is already registered.", "traceId": "00-…" }
// 400 validation
{ "title": "One or more validation errors occurred.", "status": 400, "errors": { "email": ["'Email' is not a valid email address."] }, "traceId": "00-…" }
// 500
{ "title": "Internal Server Error", "status": 500, "detail": "An unexpected error occurred.", "traceId": "00-…" }
```

`traceId` matches the server logs, so include it in bug reports.

## Other useful endpoints

- `POST /api/auth/register`: creates an unverified account and sends a verification email. It returns `201` with the user and does not sign the user in. Errors: `409` if the email is taken.
- `POST /api/auth/resend-verification`: sends a new verification email and returns `204`. Errors: `404` if no account uses the email, `409` if it's already verified.
- `POST /api/auth/login`: credential sign-in. Errors: `401` for wrong credentials, `403` until the email is verified.
- `GET /api/auth/verify-email?token=...`: verifies the email and issues a Cortex session. Errors: `400` if the token is invalid or expired.
- `POST /api/auth/refresh`: rotates the session. The refresh token comes from the `cortex_refresh_token` cookie (send no body) or from `{"refreshToken":"..."}`. Each refresh token works **once**. Always store the new one from the response or cookies. Replaying a used token revokes the whole session, so keep only one refresh in flight per session (deduplicate concurrent refreshes in NextAuth and across tabs). A failed refresh returns `401` and clears the cookies, so send the user back to sign-in.
- `POST /api/auth/logout`: revokes the session belonging to the refresh token (from the cookie or `{"refreshToken":"..."}`) and clears the cookies. It needs no access token and always returns `204`.
- `GET /scalar`: interactive API reference in Development.

## Businesses and members

All of these need a signed-in user. The business is named by `{organizationId}` in the URL, and the backend looks up the caller's membership on every request. The role is not in the JWT, so a role change or removal takes effect on the next request.

- `POST /api/organizations`: body `{"name":"...","slug":"..."}`. `slug` is optional (3–100 chars, lowercase letters, numbers and hyphens); when omitted it's derived from the name. Returns `201` with the business, and the caller becomes its `Owner`. Errors: `409` if the slug is taken.
- `GET /api/organizations`: the caller's businesses, each with the caller's `role`. Use it for the business switcher.
- `GET /api/organizations/{organizationId}` and `PUT /api/organizations/{organizationId}` (body `{"name":"...","logoUrl":"https://..."}`).
- `GET /api/organizations/{organizationId}/members`: members with `userId`, `name`, `email`, `avatarUrl`, `role`, `joinedAt`.
- `PUT /api/organizations/{organizationId}/members/{userId}`: body `{"role":"Member"}`.
- `DELETE /api/organizations/{organizationId}/members/{userId}`: removes a member, or leaves the business when `{userId}` is the caller. Returns `204`.

Roles are sent and returned as strings: `Owner`, `Admin`, `Member`. Only `Admin` and `Member` can be assigned (`400` otherwise). The owner's membership can't be changed or removed (`403`).

| | Owner | Admin | Member |
|---|---|---|---|
| View business and members | yes | yes | yes |
| Update business details | yes | yes | no |
| Invite, change and remove members | yes | yes | no |
| Search and view synchronized catalog products | yes | yes | yes |
| Connect a catalog, manage sync or request live merchant data | yes | yes | no |

A caller who is not a member gets `404`, the same as for a business that doesn't exist. A member without the needed permission gets `403`. Hide controls by role in the UI, but treat these responses as the source of truth.

## Inviting members

Nobody is added to a business directly. An owner or admin invites an email address, Cortex emails a link, and the person becomes a member only after accepting it. The invited person does not need a Cortex account when the invitation is sent.

- `POST /api/organizations/{organizationId}/invitations`: body `{"email":"...","role":"Member"}`. Sends the email and returns `201` with `id`, `email`, `role`, `invitedByName`, `createdAt`, `expiresAt`. Inviting the same email again sends a fresh link and cancels the old one. Errors: `409` if the email already belongs to a member.
- `GET /api/organizations/{organizationId}/invitations`: invitations that have not been accepted yet. Compare `expiresAt` with the current time to label expired ones.
- `DELETE /api/organizations/{organizationId}/invitations/{invitationId}`: cancels an invitation. Returns `204`, and the emailed link stops working.
- `GET /api/invitations/preview?token=...`: public. Returns `organizationName`, `organizationLogoUrl`, `email`, `role`, `invitedByName`, `expiresAt` so the accept page can say who invited whom. Errors: `400` if the link is invalid, expired or cancelled.
- `POST /api/invitations/accept`: body `{"token":"..."}`, signed-in user. Adds the caller to the business and returns it (same shape as `GET /api/organizations/{organizationId}`). Errors: `400` if the link is invalid, expired or already used, `403` if the caller is signed in with a different email than the one invited.

The email links to `/invitations/accept?token=...` on the frontend (change it with `Frontend:InvitationAcceptPath` on the backend if the page lives elsewhere). That page should:

1. Call the preview endpoint and show the business, the inviter and the invited email.
2. If nobody is signed in, send the person to sign in or register with the invited email, keeping the token, then come back.
3. On "Accept", call the accept endpoint and open the returned business.

Links last 7 days and work once. Only owners and admins can invite, list and cancel (`403` for members).

## Plans and subscriptions

Creating a business and managing members is free. Knowledge uploads, ingestion and AI answers need a paid subscription. Billing runs on Stripe: the backend returns a Stripe URL, the frontend redirects to it, and Stripe webhooks update the subscription. There is no "confirm payment" call to make from the frontend.

- `GET /api/plans`: public plan catalog, in display order. Each plan has `code`, `name`, `priceMinor` (satang, so `99000` is ฿990), `currency`, `aiAnswersPerPeriod`, `maxDocuments`, `maxStorageBytes`.
- `GET /api/organizations/{organizationId}/subscription`: the current plan, `status`, `hasPaidAccess`, `currentPeriodStart`, `currentPeriodEnd`, `paidThroughUtc`, `cancelAtPeriodEnd` and `usage` (`aiAnswersUsed`, `documentCount`, `storageBytes`). A business that never subscribed gets the `free` plan with `status: null`.
- `POST /api/organizations/{organizationId}/subscription/checkout`: body `{"planCode":"starter"}`. Returns `{"url":"..."}` for Stripe Checkout. Errors: `404` for an unknown plan, `400` for the free plan, `409` if the business already has a subscription (send the owner to the portal instead).
- `POST /api/organizations/{organizationId}/subscription/portal`: returns `{"url":"..."}` for the Stripe customer portal, where the owner switches plan, cancels or updates the card. Errors: `404` if the business has never checked out.

Stripe sends the user back to `/console/organizations/{organizationId}?tab=billing&checkout=success` or `&checkout=cancelled`, and the portal returns to `/console/organizations/{organizationId}?tab=billing`. These paths are configurable on the backend (`Stripe:CheckoutSuccessPath`, `Stripe:CheckoutCancelPath`, `Stripe:PortalReturnPath`). After a successful checkout the webhook can land a moment after the redirect, so poll the subscription endpoint until `hasPaidAccess` is `true`.

`status` is one of `Pending`, `Active`, `PastDue`, `Cancelled`, `Expired`. Use `hasPaidAccess` to decide what to unlock, not `status`: a cancelled or past-due subscription keeps access until `paidThroughUtc`.

| | Owner | Admin | Member |
|---|---|---|---|
| View subscription and usage | yes | yes | no |
| Start checkout, open portal | yes | no | no |

Paid features answer `402` when they are locked, with a `code` in the problem details:

```json
{ "title": "Payment Required", "status": 402, "detail": "An active subscription is required for this feature.", "code": "subscription_required" }
```

- `subscription_required`: no paid access. Show the upgrade prompt.
- `quota_exceeded`: the plan's AI answer allowance, document limit or storage limit is used up. Only that operation is paused; the workspace and existing knowledge stay available. AI answers reset at the next billing period.

## Uploading documents

Files go straight from the browser to storage (S3, or MinIO locally). The API never receives the bytes. An upload takes three calls:

1. `POST /api/organizations/{organizationId}/documents` with `{"fileName":"menu.pdf","contentType":"application/pdf","sizeBytes":123456}` taken from the `File` object. It returns `201` with `document`, `uploadUrl`, `method` (`PUT`), `headers` and `expiresAt` (15 minutes).
2. `PUT` the file to `uploadUrl` with exactly the returned `headers`, and no `Authorization` header:
   ```js
   await fetch(session.uploadUrl, { method: session.method, headers: session.headers, body: file });
   ```
   Storage answers `403` if the `Content-Type` or the size differs from what was declared in step 1.
3. `POST /api/organizations/{organizationId}/documents/{documentId}/complete`. It returns the document with status `Pending`. A `409` means the file has not arrived yet: retry after the PUT finishes. A `400` means the stored file did not match, and the document was removed.

Allowed types: `application/pdf`, `application/vnd.openxmlformats-officedocument.wordprocessingml.document` (DOCX), `text/plain`, `text/markdown`, `text/csv`, up to 50 MB each. Browsers often leave `file.type` empty for `.md` files, so map the extension yourself. Starting an upload counts against the plan's document and storage limits right away, so it can answer `402` (see above). Delete an upload you abandon to free its share.

Other endpoints:

- `GET /api/organizations/{organizationId}/documents`: all documents, newest first.
- `GET /api/organizations/{organizationId}/documents/{documentId}`: one document. After `complete`, poll it every few seconds until `status` is `Ready` or `Failed`.
- `GET /api/organizations/{organizationId}/documents/{documentId}/download`: returns `{"url":"...","expiresAt":"..."}`, a link to the original file that works for 5 minutes.
- `DELETE /api/organizations/{organizationId}/documents/{documentId}`: deletes the document and its file, including an upload in progress.

`status` is one of `AwaitingUpload`, `Pending`, `Processing`, `Ready`, `Failed`. After `complete`, the backend queues the file for ingestion: it moves to `Processing` when the worker starts and to `Ready` when the assistant can use it, with `chunkCount` set to the number of pieces it was split into. When it is `Failed`, `error` holds a short message you can show the user, such as "The PDF is password protected." Processing can take a minute or more for large files.

| | Owner | Admin | Member |
|---|---|---|---|
| List, view, download | yes | yes | yes |
| Upload, delete | yes | yes | no |

Locally, Docker Compose runs MinIO with uploads at `http://localhost:9000` and its console at `http://localhost:9001`. MinIO accepts browser uploads from any origin. An AWS bucket needs a CORS rule that allows `PUT` and `GET` from the frontend origin, with the `Content-Type` header.

### Local Stripe setup

Set `Stripe__SecretKey`, `Stripe__WebhookSecret`, `Stripe__Prices__starter` and `Stripe__Prices__growth` (see `.env.example`). Create two monthly THB prices in Stripe test mode and enable plan switching in the customer portal settings. Forward webhooks with `stripe listen --forward-to localhost:5203/api/webhooks/stripe` and use the signing secret it prints. The endpoint needs `checkout.session.completed`, `customer.subscription.created`, `customer.subscription.updated`, `customer.subscription.deleted`, `invoice.paid` and `invoice.payment_failed`.

## Product catalog integration

Use `/api/organizations/{organizationId}/catalog` as the base. The [catalog guide](CATALOG_INTEGRATION.md) includes request bodies, all 14 operations and a local Scalar walkthrough.

### Connect and monitor a store

1. Owners and Admins can send a merchant connection to `POST /integration/test`. Use the sanitized sample and `fieldPaths` to build the mapping. Submit the full configuration to `POST /integration/preview` and show the per-item errors beside the mapped fields.
2. Send the same body to `POST /integration`. A `201` includes the sanitized settings. If enabled, the first sync is already queued. Read settings later with `GET /integration`. Keep the credential field blank when editing. Store only the `hasCredentials` indicator in UI state. Never put credentials in URLs, browser storage, logs or analytics.
3. Use `PUT /integration` for a full replacement. Omit `authentication.value` to preserve it for the same origin, auth type and header. Supply a new credential after those change. Setting `isEnabled` to `false` suspends sync and live requests. `DELETE /integration` permanently removes imported data and history.
4. `POST /sync` returns `202` and the operation `id`. Repeated clicks reuse pending or running work. Poll `GET /sync/status` while `latest.status` is `Pending` or `Running`. Show `Completed`, `Partial` or `Failed` and the counters. Use `GET /sync/history?page=1&pageSize=20` for earlier operations.

### Search and verify

All members can use `GET /products?search=running+shoes&color=red&size=42&maxPrice=150&currency=USD&inStock=true`. Results include `items`, `total`, `page` and `pageSize`. Attributes use mapped keys. One active variant must satisfy all offer filters. A matching product still includes all its active variants. Use `GET /products/{id}` for stored details.

Show live controls only to Owners and Admins. Check `capabilities.liveSearch` before `GET /products/live-search` and `capabilities.liveVerification` before `GET /products/{id}/live` or `POST /products/verify`. Use the Cortex UUIDs returned by local search. A live search hit can have a null `id` until imported.

```json
{
  "items": [
    { "productId": "af6e3160-f154-4360-9aca-b59ae073fab0" },
    { "productId": "57228746-ea33-49ba-924f-4e55bf79dd2c", "variantId": "9fad55de-ef71-4937-8508-217b6b76a55e" }
  ]
}
```

Verification accepts one to five selections and returns an array in input order. Check each entry's `freshness` and use `variant` for a selected offer. `live` includes a verification time on the product. `synced` is stored data. Mark `stale` prices as unverified, and handle `unavailable` without displaying a price. A null `isAvailable` means unknown. Never treat it as in stock. Render merchant strings as text and treat external product and image URLs as untrusted.

## Website widget configuration

Each organization has at most one widget. Owner and Admin can manage it; Members cannot.
Configuration is free to manage. Public configuration contains appearance only; it does not grant paid chat access.

- POST /api/organizations/{organizationId}/widget: create (201); returns 409 if one already exists.
- GET /api/organizations/{organizationId}/widget: read configuration (404 if absent).
- PUT /api/organizations/{organizationId}/widget: replace settings, including enable/disable.
- POST /api/organizations/{organizationId}/widget/rotate-public-id: immediately invalidate the old public ID. Update the installed snippet afterward.

POST and PUT accept name (1-100 characters), greeting (1-1000 characters), primaryColor (#RRGGBB),
position (left or right), allowedOrigins (array), and isEnabled (defaults to true).
For example: {"name":"Store assistant","greeting":"Hello!","primaryColor":"#3157d5","position":"right","allowedOrigins":["https://example.com"],"isEnabled":true}

Use exact origins (scheme, hostname, optional port), with no paths, query strings, credentials, fragments, or wildcards.
HTTPS is required except for HTTP loopback development origins, such as http://localhost:3000.
List each subdomain explicitly. Between 1 and 20 origins are required.
Responses include id, publicId, appearance fields, allowedOrigins, isEnabled, createdAt and updatedAt.

## Installing the saved widget

Call `GET /api/organizations/{organizationId}/widget/embed` using the owner's or admin's session. The JSON response includes `publicId`, `scriptUrl` and `snippet`. Display the returned snippet for copying into the business website. Configure its exact origin on the widget beforehand. After rotating the public ID, replace the installed snippet.

Set `Widget__PublicBaseUrl` to the externally accessible HTTPS API address (HTTP loopback for development). Set `Widget__AiBaseUrl` to the Python retrieval service base address accessible from the API process. On a multi-instance deployment share the ASP.NET Data Protection key ring for visitor sessions.

The script loads the saved appearance via credential-free POST to `/api/public/widgets/{publicId}/session` and mounts a launcher in a shadow root. If the website enforces Content Security Policy, its script and connection policies must permit the API address and its style policy must permit the loader's styles. Visitors submit questions and optional conversation identifiers to `/api/public/widgets/{publicId}/messages`. Each request carries a short-lived session bound to the widget and origin. Public widget content is available to anonymous visitors. Origin checks control browser embedding. The API resolves the organization from the widget, checks paid access and answer quota, and returns the completed Python service answer. Configure and run ingestion and retrieval against the same organization data.

Apply the AddWidgets migration through the usual deployment migration step.

### Visitor conversations

Deploy the additive `AddWidgetConversations` migration before rolling out the API and its bundled widget. The existing embed code still works. A cached older widget can send single questions until the browser refreshes. Older in-flight sessions renew on 401. Previous transient chats cannot be backfilled.

All paths below are relative to `/api/public/widgets/{publicId}/`. Requests use the allowed browser Origin, omit cookies and must not be cached. The widget handles these calls directly. No Next.js proxy or dashboard change is required.

1. POST `session` with an empty body on first visit. The response includes `config`, `visitorToken` and `session`. On later visits and 401, POST JSON `{"visitorToken":"<saved token>"}` to renew the 20-minute session and retry once.
2. POST `messages` as shown below. Generate a fresh UUID for each new question. Reuse it when retrying the same request. Pass the returned conversation ID to continue the thread. New chat resets the ID to null. The first successful exchange creates the chat and its title.
3. Use `Authorization: Bearer <session>` for the GET and DELETE calls. GET `conversations` returns up to 20 summaries (id, title, updatedAt) newest first. GET `conversations/{id}/messages` returns the latest 50 lines (id, sequence, role, content, createdAt) oldest first. Both responses contain `items` and `nextCursor`. Request older results with `?before=<nextCursor>` until it is null. Prepend older message pages.
4. DELETE `conversations/{id}` permanently removes the chat and messages and returns 204. Unknown, expired and unowned threads return 404. A 409 means another write for the visitor is in progress. Retry after it finishes. The existing quota policy applies only to new AI answers.

Example message request

```json
{
  "session": "<short-lived session>",
  "conversationId": null,
  "requestId": "81f7e6ac-d099-457c-a2f8-e46d7bde8672",
  "question": "What is your refund policy?"
}
```

Example response

```json
{
  "conversationId": "cf446bd5-924d-46ac-bc76-f3009ccb3081",
  "messageId": "19bd982a-a6a9-498d-966f-8f9213753c08",
  "answer": "You can request a refund within 30 days."
}
```

For product matches, the response and the corresponding assistant line in history also include a `recommendations` array. Each entry has `name`, optional `price`, `currency`, `url`, `imageUrl` and `explanation`, and a `stale` flag. Display the entries in order. Keep the price and availability warning visible when `stale` is true. The text in `answer` (or `content` in history) remains available for text clients and AI context. Retries and history show the original offers, so check the merchant page for current terms. If the host limits images with Content Security Policy, allow the merchant's image domains in `img-src` to show thumbnails.

The browser stores the opaque visitor credential and active conversation ID per website origin and widget endpoint. Anyone using the same browser profile on that site or scripts running on that origin can access that visitor's history. Treat tokens as secrets. Never log credentials or put them in URLs. Clearing storage or rotating the widget ID loses access. Blocked storage limits continuity to the open page. History is held in PostgreSQL. Chats expire 30 days after the last successful exchange. Background cleanup runs on startup and every 12 hours. Reading history does not reset expiry.

### AI service handoff

The backend sends POST `/policy/stream` with the newest three completed exchanges in chronological order, up to 4,000 Unicode characters per message. A new chat sends an empty history. The current question appears separately. The existing SSE token and done events remain unchanged.

```json
{
  "organizationId": "633bd860-ed3a-405e-8062-65892bf23b46",
  "question": "What about digital products?",
  "history": [
    { "role": "user", "content": "What is your refund policy?" },
    { "role": "assistant", "content": "You can request a refund within 30 days." }
  ]
}
```

For contextual retrieval, use the prior turns to resolve the new question before embedding or searching. For example, search for the refund policy for digital products. Treat previous replies as conversational context and ground policy claims in the organization's retrieved documents.

### Local verification

Run `dotnet test` with Docker available for PostgreSQL Testcontainers. From the repository root, run `node test/widget-history.cjs` with Edge and playwright-core available to test desktop and mobile flows with simulated API responses.
