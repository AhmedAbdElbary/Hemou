# Model Swap Runbook

Hemou supports swapping chat/embedding hosting modes via configuration (`Hemou:Ai:HostingMode`) without rebuilding container images.

## 1. Supported Hosting Modes
| `HEMOU_AI_HOSTING_MODE` | `HEMOU_AI_PROVIDER` | Typical `HEMOU_AI_ENDPOINT` | Notes |
| :--- | :--- | :--- | :--- |
| `Ollama` | `Ollama` | `http://ollama:11434` | Local CPU/GPU container (`--profile local-ai` in prod) |
| `Vllm` | `OpenAI` | `https://vllm.internal:8000/v1` | Remote GPU vLLM OpenAI-compatible endpoint |
| `Hosted` | `AzureOpenAI` \| `OpenAI` | `https://<resource>.openai.azure.com/` | Requires `HEMOU_AI_API_KEY` |

## 2. Swap Procedure
1. Update `HEMOU_AI_HOSTING_MODE`, `HEMOU_AI_PROVIDER`, `HEMOU_AI_ENDPOINT`, `HEMOU_AI_CHAT_MODEL`, and (if hosted) `HEMOU_AI_API_KEY` in `.env`.
   - **Important:** Do not change `HEMOU_AI_EMBEDDING_MODEL` or `HEMOU_AI_EMBEDDING_DIMENSIONS` without re-indexing embeddings.
2. Recreate `api`:
   ```bash
   docker compose -f docker-compose.yml -f docker-compose.prod.yml up -d --no-deps api
   ```
3. Verify AI health:
   ```bash
   curl -fsS "https://${HEMOU_PUBLIC_HOSTNAME}/api/health/ai"
   ```
