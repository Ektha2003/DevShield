# Docker Compose design

| Service | Local docker-compose.yml | Production docker-compose.prod.yml |
| --- | --- | --- |
| frontend | Build frontend Dockerfile with local development configuration | Pull GHCR digest and bind 127.0.0.1:8080 to HTTP |
| api | Build backend Dockerfile from repo root to include analysis tooling | Pull GHCR digest and bind 127.0.0.1:8081 to HTTP |
| db | PostgreSQL with persistent development volume | PostgreSQL with persistent production volume and zero published ports |
| migrate | One-shot EF migration command when explicitly run | Run the API release image as a one-shot migration service with dedicated credentials |
| analyzer | Same parser boundary as production | Bounded, non-root parser subprocess inside API, with filesystem and network restrictions enforced per invocation |

API and migrations share a private data network with PostgreSQL. Only API and frontend need loopback proxy bindings. API has controlled GitHub egress. Keep PostgreSQL health checks and API readiness separate, and use readiness checks in deployment. Use named volumes for database data, separate local/prod project names and server-owned secret files mounted at runtime. The example env files document non-secret variables and secret file locations. Use restart policies on long-running services, bounded log rotation and resource limits. Verify both rendered Compose configs, then exercise the production network and release procedure on the VPS.
