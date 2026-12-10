# Architecture Decision Records

One file per decision. Status: `proposed` → `accepted` (or rejected / `superseded by ADR-NNN`). Template: [../templates/adr.md](../templates/adr.md).

| ADR | Decision | Status | Requirements |
|---|---|---|---|
| [ADR-001](ADR-001-tenant-wide-shared-entities.md) | Tenant-wide shared entities generated from the canonical catalog; apps bind instead of copying | proposed | CM-01, CM-03, CM-17–20, PV-04, PV-06 |
| [ADR-002](ADR-002-standard-operations-server-side.md) | Standard operations as catalog contracts, implemented by adapters, invoked server-side through IntegrationsApi | proposed | CM-04–13, CM-21, PV-07–09 |
| [ADR-004](ADR-004-organization-and-delegation.md) | One organization model (HR module tables, evolved, linked to users, read through one directory) and one delegation model | proposed | MVP-06–09, SL-13, PV-02, PV-04 |

Candidates: ADR-003 one connector framework (branch SDK vs `Connectors.Json` vs Builders HTTP connectors) · ADR-005 record attributes and data scopes ([authorization design §3](../design/authorization-and-data-access.md#3-organization-dimension-record-attributes-and-data-scopes--adr-005-candidate)) · ADR-006 future of the unwired modular projects (Identity.Api, Rules, Workflows) · ADR-007 customer-side integration agent for SaaS tenants ([deployment models §10](../architecture/deployment-models.md)).