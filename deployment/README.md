# VPS deployment architecture

For the existing shared aaPanel server, use the [manual Apache procedure](manual/README.md). It preserves the existing database and does not install Nginx or replace other sites. The following design describes the separate standalone topology.

Run Docker Engine and Compose on Ubuntu 24.04 LTS. Host Nginx owns ports 80/443 and Certbot renews the domain certificate. SSH is key-only and access-restricted. Nginx proxies to loopback-only frontend/API bindings. PostgreSQL joins a private network with API and migrator. Disable the public Hangfire dashboard.

| Route | Upstream |
| --- | --- |
| / | Frontend Nginx serving Vite assets and SPA fallback |
| /api/ | ASP.NET Core with original path retained |
| /hubs/ | ASP.NET Core with upgrade headers and suitable streaming timeouts |
| /health | Minimal ASP.NET Core health route |

Trust only the deployment-configured host proxy address as observed on the Docker network. Replace inbound forwarding headers at the edge and set the canonical host. Apply TLS redirect, CSP appropriate to the frontend, HSTS after TLS validation, and content-type, referrer and frame protections. Verify secure cookies and WebSocket connectivity over HTTPS. [Microsoft ASP.NET Core and Nginx hosting guide](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/linux-nginx?view=aspnetcore-10.0)

Build frontend and API images in CI and publish to GHCR from trusted refs. Deploy using a production GitHub environment, pinned SSH host key and restricted deploy account. On the VPS serialize releases, retain previous image digests, back up before schema changes, run a one-shot migrator, then switch images and probe health with retries. Roll back images only against compatible schema. For incompatible changes, pause writes and follow a deliberate database recovery procedure.

Planned scripts include setup-vps, deploy, rollback, backup-db, restore-db and health-check. Schedule daily encrypted logical backups and a weekly restore drill to a separate database. Keep an encrypted copy off the VPS at a maintainer-controlled destination. Proposed targets are at most 24 hours of data loss and 2 hours to restore, pending measured drills.
