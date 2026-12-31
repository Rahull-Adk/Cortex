# Ingestion contract

How the Cortex API and the Python ingestion worker talk to each other. The API owns documents, statuses and the database schema. The worker owns parsing, chunking, contextualizing and embedding.

```
API ──(jobs queue)──▶ worker ──▶ S3 GetObject
 ▲                       │
 │                       ├──▶ PostgreSQL: document_chunks
 └──(results queue)──────┘
```

1. A user uploads a file to S3 and the API confirms it. The document is now `Pending`.
2. Within a few seconds the API sends a `document.ingest` job to the **jobs queue**.
3. The worker downloads the file, writes its chunks to `document_chunks`, and reports each step on the **results queue**.
4. The API reads the results and moves the document to `Processing`, then `Ready` or `Failed`.

## Queues

| Queue | Sent by | Read by | Dead-letter queue |
| --- | --- | --- | --- |
| `cortex-ingestion-jobs` | API | worker | `cortex-ingestion-jobs-dlq`, after 5 receives |
| `cortex-ingestion-results` | worker | API | `cortex-ingestion-results-dlq`, after 5 receives |

- Both are standard queues, not FIFO. Delivery is **at least once**, so either side can receive the same message twice.
- Set the jobs queue's visibility timeout to longer than the slowest ingestion, for example 15 minutes. For very long files, extend it with `ChangeMessageVisibility` while working.
- Delete a job message only after the result is sent. If the worker crashes, SQS redelivers the job; after 5 attempts it moves to the dead-letter queue.
- All message bodies are JSON with camelCase names and a `version` field. Everything here is version `1`.

## Job message (API → worker)

```json
{
  "type": "document.ingest",
  "version": 1,
  "documentId": "4c1f8f4e-2b8a-4d1e-9a51-6f0f4a1d2b77",
  "organizationId": "9d2e1b3a-7c44-4f0b-8e2d-1a5b6c7d8e9f",
  "bucket": "cortex-documents",
  "key": "orgs/9d2e1b3a-7c44-4f0b-8e2d-1a5b6c7d8e9f/documents/4c1f8f4e-2b8a-4d1e-9a51-6f0f4a1d2b77.pdf",
  "contentType": "application/pdf",
  "sizeBytes": 248133,
  "fileName": "Menu 2026.pdf",
  "queuedAt": "2026-11-30T10:00:00Z"
}
```

| Field | Notes |
| --- | --- |
| `bucket`, `key` | Download with `s3.get_object(Bucket=bucket, Key=key)` using the worker's own IAM key. |
| `contentType` | One of `application/pdf`, `application/vnd.openxmlformats-officedocument.wordprocessingml.document`, `text/plain`, `text/markdown`, `text/csv`. |
| `sizeBytes` | Exact size of the stored file. At most 50 MB. |
| `fileName` | The user's original name, for display or chunk metadata. Never use it as a path. |

## Result messages (worker → API)

```json
{
  "type": "ingestion.succeeded",
  "version": 1,
  "documentId": "4c1f8f4e-2b8a-4d1e-9a51-6f0f4a1d2b77",
  "organizationId": "9d2e1b3a-7c44-4f0b-8e2d-1a5b6c7d8e9f",
  "chunkCount": 42,
  "error": null,
  "occurredAt": "2026-11-30T10:03:12Z"
}
```

| `type` | When | Effect in the API |
| --- | --- | --- |
| `ingestion.started` | Optional, when work begins | `Pending` → `Processing` |
| `ingestion.succeeded` | After the chunks are committed | → `Ready`, stores `chunkCount` |
| `ingestion.failed` | The file can't be ingested | → `Failed`, stores `error` |

- `documentId`, `organizationId`, `type` and `version` are required. `chunkCount` (0 or more) belongs on `succeeded`, and `error` on `failed`.
- **Users see `error`.** Keep it short and plain, such as "The PDF is password protected." Never include stack traces or internal details. The API cuts it at 2,000 characters.
- Send `failed` only for problems a retry won't fix (unreadable file, unsupported content). For temporary problems such as an embedding API outage, don't delete the job: let SQS redeliver it.
- Results that no longer apply are acknowledged and ignored. Examples: a duplicate, a `started` after `succeeded`, or a result for a document the user deleted.
- A message the API can't read (bad JSON, unknown `type`, wrong `version`) stays on the queue and ends up in `cortex-ingestion-results-dlq`.

## The chunks table

The API's migrations create this table. The worker only inserts and deletes rows; it never changes the schema.

```sql
CREATE TABLE document_chunks (
    id uuid PRIMARY KEY,
    document_id uuid NOT NULL REFERENCES documents (id) ON DELETE CASCADE,
    organization_id uuid NOT NULL REFERENCES organizations (id) ON DELETE CASCADE,
    chunk_index integer NOT NULL,
    content text NOT NULL,
    context text NULL,
    embedding vector NULL,
    token_count integer NULL,
    metadata jsonb NOT NULL DEFAULT '{}'::jsonb,
    created_at timestamp with time zone NOT NULL DEFAULT now(),
    UNIQUE (document_id, chunk_index)
);
```

| Column | Use |
| --- | --- |
| `id` | Generate a UUID per chunk. |
| `organization_id` | Copy it from the job. Retrieval always filters by business. |
| `chunk_index` | 0, 1, 2… in document order. |
| `content` | The chunk text. |
| `context` | The short note the LLM writes about where the chunk sits in the document (contextual retrieval). |
| `embedding` | The vector. Its size isn't fixed yet; once the embedding model is chosen, the API adds a fixed size and an HNSW index in a migration. |
| `metadata` | Anything useful for citations: page number, heading, and so on. |

### Rules for writing chunks

1. **Replace, don't append.** In one transaction, run `DELETE FROM document_chunks WHERE document_id = $1`, then insert all chunks. A redelivered job then gives the same result.
2. **Commit before reporting.** Send `ingestion.succeeded` only after that transaction commits.
3. **A deleted document is not an error.** If the insert fails with a foreign-key violation (SQLSTATE `23503`), the user deleted the document while it was being processed. Roll back, delete the job message, and send nothing.
4. Deleting a document, or a whole business, deletes its chunks automatically through the foreign keys.

## Timeouts

If a document stays `Pending` (after being queued) or `Processing` for more than 2 hours without a result, the API marks it `Failed` with "Ingestion timed out." A late `succeeded` for it is then ignored. This setting is `Sqs:IngestionTimeoutMinutes`.

## Access the worker needs

IAM policy for the worker's key:

```json
{
  "Version": "2012-10-17",
  "Statement": [
    {
      "Effect": "Allow",
      "Action": ["sqs:ReceiveMessage", "sqs:DeleteMessage", "sqs:ChangeMessageVisibility", "sqs:GetQueueAttributes"],
      "Resource": "arn:aws:sqs:REGION:ACCOUNT:cortex-ingestion-jobs"
    },
    {
      "Effect": "Allow",
      "Action": "sqs:SendMessage",
      "Resource": "arn:aws:sqs:REGION:ACCOUNT:cortex-ingestion-results"
    },
    {
      "Effect": "Allow",
      "Action": "s3:GetObject",
      "Resource": "arn:aws:s3:::BUCKET/*"
    }
  ]
}
```

The API's key needs `sqs:SendMessage` on the jobs queue, and `sqs:ReceiveMessage`, `sqs:DeleteMessage` and `sqs:GetQueueAttributes` on the results queue.

PostgreSQL role for the worker, which can only touch chunks:

```sql
CREATE ROLE cortex_ingestion LOGIN PASSWORD 'choose-a-strong-password';
GRANT CONNECT ON DATABASE cortex TO cortex_ingestion;
GRANT USAGE ON SCHEMA public TO cortex_ingestion;
GRANT SELECT, INSERT, DELETE ON document_chunks TO cortex_ingestion;
```

The database needs the `pgvector` extension available. The API's migration runs `CREATE EXTENSION IF NOT EXISTS vector`.

## Local development

The API, worker and policy search service must use the **same PostgreSQL database**. Each database needs its own pair of queues. A local API sharing AWS queues with a hosted worker can successfully upload a file to S3 and then fail because the worker cannot see the local document row. A results consumer connected to the wrong database can also acknowledge and discard another environment's results.

### Host API and PostgreSQL with Docker Desktop and AWS S3

Use `docker/compose.ingestion.yml` to run just the document service and ElasticMQ on loopback. This assumes the API runs on the host, the AI image is built locally (`cortex-ai-infra-rag-service:latest` by default), and the AI project's `.env` has matching S3 settings and valid Voyage and Groq keys. The compose file overrides the worker's database and both queues. Leave the main compose stack's ElasticMQ stopped to avoid a port conflict.

From the backend root, set `CORTEX_LOCAL_DB` in the shell to the API's local connection string with `host.docker.internal` in place of `localhost`. Use the same port, database name and credentials. For local PostgreSQL without TLS, include `SSL Mode=Disable`. Keep the connection string out of source control.

```sh
docker compose --env-file ../Cortex-AI-infra/.env -f docker/compose.ingestion.yml up -d
```

Use the local SQS user secrets in the [API setup](README.md) and set `Widget:PolicyBaseUrl` to `http://127.0.0.1:8000`. Restart the API after changing settings. This optional address controls document answers at `/policy/stream` and defaults to `Widget:AiBaseUrl`. Catalog and website requests continue to use `Widget:AiBaseUrl`.

Both containers restart with Docker unless manually stopped. After rotating model keys, rerun the compose command to recreate the document service. Verify that each upload reaches `Ready` and its chunk count matches the rows in the API database.

### Standalone queue testing

`docker compose up postgres elasticmq` starts PostgreSQL with pgvector on `localhost:5433` and ElasticMQ, a local SQS, on `localhost:9324` (UI at `http://localhost:9325`). ElasticMQ accepts any access key.

| Queue | Local URL |
| --- | --- |
| jobs | `http://localhost:9324/000000000000/cortex-ingestion-jobs` |
| results | `http://localhost:9324/000000000000/cortex-ingestion-results` |

In boto3, pass `endpoint_url="http://localhost:9324"` to the SQS client. To play the worker by hand with the AWS CLI:

```sh
aws --endpoint-url http://localhost:9324 sqs receive-message --queue-url http://localhost:9324/000000000000/cortex-ingestion-jobs
aws --endpoint-url http://localhost:9324 sqs send-message --queue-url http://localhost:9324/000000000000/cortex-ingestion-results --message-body '{"type":"ingestion.succeeded","version":1,"documentId":"…","organizationId":"…","chunkCount":3}'
```
