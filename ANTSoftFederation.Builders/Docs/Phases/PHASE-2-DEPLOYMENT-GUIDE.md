# Phase 2 deployment guide

Deploy Phase 2 with the existing `ANTSoftFederation.AppHost` configuration and Builder services. Required dependencies include the configured PostgreSQL runtime database, metadata database, Redis/RabbitMQ where enabled by the application, email configuration for email actions, and Ollama for local AI proposals. Do not substitute Compose topology or apply production migrations without reviewing the actual target deployment.

Configure the local model (`AI:Local:Model`, default `qwen3:8b`) and inference timeout (`AI:Local:RequestTimeoutSeconds`, default 900). Configure connector credentials through Builder's secret-reference mechanism; never place secrets in workflow JSON or AI prompts. Restrict Builder and Ollama endpoints to intended internal/public routes and configure external destination policy.

Start using the repository's standard Aspire workflow. Confirm dependency readiness and apply reviewed database migrations using the deployment team's normal process. This guide does not assert that the current worktree has been built or deployed; no such commands were run here.
