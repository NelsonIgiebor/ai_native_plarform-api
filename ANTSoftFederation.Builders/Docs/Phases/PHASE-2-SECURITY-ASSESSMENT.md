# Phase 2 security assessment

## Source-level controls observed

- Workflow metadata operations scope queries by tenant/application and use application edit/view policies.
- AI workflow proposals are scoped by tenant, application, owner and purpose; acceptance requires draft application edit access.
- Connector references are checked against enabled connectors belonging to the application.
- Workflow task completion checks record access, direct assignee or role membership, active delegation, and requester-separation policy.
- External connector execution uses server-side connector metadata and protected credentials; endpoint validation, redirect/proxy disabling, DNS-pinned public outbound sockets, and IPv4 special-use range filtering (including 192.0.1.0/24) are implemented in Builder services.
- Workflow actions and record-trigger events are durable database outboxes with leases, bounded retries, and audit history.
- Delegations support named users and application roles within one application; active membership and delegation windows are rechecked when listing or deciding tasks.

## Not established by this review

These source observations are not a penetration test or cross-tenant integration-test result. Build/test verification was not run. The following remain mandatory before production certification: cross-tenant negative tests; role/group/delegation boundary tests; SSRF and DNS-rebinding tests; concurrent/replayed approval tests; worker restart and outage tests; and idempotency tests against external services. External side effects can be duplicated across the send/acknowledgement crash window if the remote system lacks idempotency support.
