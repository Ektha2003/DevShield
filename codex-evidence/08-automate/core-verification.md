# Automation results

Signed PR synchronize events generated checks without manual sync. The demo's push-triggered, read-only workflow emitted attempt-specific result archives. The restored PR's verified artifact contained four passes. Workflow observations feed the versioned analysis key for matching jobs. Delivery retries use a bounded background drain and sanitized failure codes.

The [Compose smoke workflow](../../.github/workflows/compose-smoke.yml) uses a disposable Ubuntu runner with generated test configuration. [First run](https://github.com/Ektha2003/DevShield/actions/runs/49329609757) failed health with a 502. [Second run](https://github.com/Ektha2003/DevShield/actions/runs/49467749447) verified Nginx, HTTPS, React deep links, protected endpoint responses, signed and unsigned pings, a registered Hangfire server and schema survival across database restart. No production deployment permissions are used.

[Final smoke run](https://github.com/Ektha2003/DevShield/actions/runs/49469151317) also passed for commit 5868615, including the frontend publication polling change.
