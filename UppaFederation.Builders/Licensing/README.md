# Builder licensing

Builder uses the reusable `UppaFederation.Licensing` class library for license contracts and signature verification. Builder-specific fingerprinting, deployment-mode policy, HTTP enforcement, and status reporting remain in `UppaFederation.Builders`.

Vendor-signed, server-bound licenses apply to on-premise deployments only. Licensing is disabled by default; hosted installations bypass licensing regardless of the licensing switch.

## Configuration

Configure these settings through the deployment secret/configuration provider:

- `Deployment__Mode=OnPremise` to select on-premise licensing. The default is `Hosted`.
- `Licensing__Enabled=true`
- `Licensing__Enforce=true`
- `Licensing__LicenseFilePath=/var/lib/uppa/license.json` (or another readable mounted path)
- `Licensing__InstallationIdPath=/var/lib/uppa/installation-id` (writable persistent path outside the tenant database)
- `Licensing__PublicKeyPem` with the vendor RSA public key PEM
- `Licensing__GracePeriodDays=30`

Use a separate persistent volume for the installation ID and license file. Keep it out of tenant database backups where practical. An operator can retrieve the current fingerprint and license state from the authenticated, SystemAdmin-only `GET /api/v1/license/status` endpoint.

## License file format

The license file is JSON with a base64-encoded UTF-8 JSON payload and a base64 RSA/SHA-256 signature over the exact payload bytes:

```json
{
  "payload": "<base64 of UTF-8 JSON payload>",
  "signature": "<base64 RSA/SHA-256 PKCS#1 v1.5 signature>"
}
```

The signed payload uses camel-case JSON properties:

```json
{
  "licenseId": "license-identifier",
  "customerId": "customer-identifier",
  "boundFingerprint": "<fingerprint from license status endpoint>",
  "issuedUtc": "2026-01-01T00:00:00Z",
  "expiresUtc": "2027-01-01T00:00:00Z",
  "licensedServerCount": 1,
  "features": ["builder", "workflow"]
}
```

The signing private key must remain in the vendor licensing environment and must never be shipped to Builder or stored in customer configuration. The verifier uses RSA/SHA-256. The `licensedServerCount` is signed metadata; local validation binds this license file to one fingerprint. Enforcing a shared multi-server seat pool across different on-prem servers requires a vendor-operated activation service, because isolated installations cannot coordinate their activation counts.

## Fingerprint and operational limits

The fingerprint is a SHA-256 digest derived from a persisted installation ID, available Linux DMI product UUID, Linux machine ID, and machine name. It can change after a restore, rehost, or hardware change; issue a replacement license through the vendor rehost process. Container deployments should mount a persistent writable path for the installation ID. Hardware identifiers may not be visible inside containers, so fingerprint the actual deployment and issue its license against the reported value.

Without a vendor activation service, a customer controlling the host can clone disks/VMs or patch local software. This implementation provides signed local license validation and installation binding; it does not claim to provide tamper-proof counting of multiple isolated servers.
