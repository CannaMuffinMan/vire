# pg SQL contracts blocked (no stubs)

- Table names stay in the private schema
- Live `SELECT` results from production or staging
- `DATABASE_URL`, passwords, hosts, ports 7099/8778/15435
- Stripe ids, emails, IPs, user payloads
- `prisma migrate deploy`
- Row samples from any model
