---
title: Glossary — Turkish ↔ English ↔ Code
status: draft
owner: TBD
last_verified: 2026-12-10
sources:
  - confluence: 1703937 (v2)
  - confluence: 3768321 (v1)
  - confluence: 4423683 (v1)
---

# Glossary — Turkish ↔ English ↔ Code

Product pages and users speak Turkish; code and docs use English. Use the **English term** in code, docs, Jira and commit messages. The **Code name** column shows what the term is called in the code today (from the code inventory of 2026-12-08; `—` = not in code; `TBD` = not checked yet). Paths under `Services/` are in `Api/UppaFederation.Builders/`.

## Business terms

| Turkish (and synonyms in use) | English term | Meaning | Code name |
|---|---|---|---|
| Satınalma | Purchasing | Procurement domain; the Phase 1 app | Template `purchase-starter` (`Api/UppaFederation.Builders/Data/BuiltInPurchaseTemplate.cs`) |
| Satınalma Talebi (SAT, Malzeme Talebi) | Purchase Request | Internal request to buy material; precedes an order | Template objects `purchase-requests`, `request-lines` |
| Hizmet | Service | A purchased service, bought like a material (MVP-10, MVP-13) | — |
| Teklif | Quote (supplier quote) | Vendor's offer for a request | Template objects `quote-requests`, `supplier-quotes` |
| Mal ve Hizmet Kabulü | Goods/Service Receipt | Confirms delivered goods or performed service | Template objects `goods-receipts`, `goods-receipt-lines` |
| Alış Faturası | Purchase Invoice | Vendor invoice, matched against order and receipt | Template objects `invoices`, `invoice-match-results` |
| Vekalet | Delegation | Temporary transfer of approval authority (MVP-08) | `Endpoints/Workflow/WorkflowDelegationsEndpoints.cs`; template object `approval-delegations` |
| Unvan | Job Title | | HR entity `JobTitle` |
| Birim çevrimi | Unit Conversion | Conversion between units of a material | — |
| Satınalma Siparişi (SAS, Alım Siparişi) | Purchase Order | Order placed with a vendor | Template objects `purchase-orders`, `purchase-order-lines` |
| Açık Sipariş | Open Order | Order whose delivery is not completed and that is not cancelled | — |
| Geciken Sipariş (Termin Geçmiş Sipariş, Gecikmiş Sipariş) | Late Order | Open order whose due date has passed | — |
| Termin / Teslim Tarihi | Due Date / Delivery Date | Promised delivery date of an order line | TBD |
| Kalan Sipariş Miktarı | Remaining Order Quantity | Ordered quantity − received quantity | — |
| Malzeme Kartı (Stok Kartı, Ürün Kartı) | Material (material master) | Master record of a material/item | Canonical entity `material`; template object `products` (not linked) |
| Malzeme Kodu / Adı | Material Code / Name | Identifier and name of a material | Canonical `material.code`, `material.name` |
| Malzeme Türü: Hammadde, Yarı Mamul, Mamul | Material Type: Raw Material, Semi-finished Good, Finished Good | Classification of a material | Canonical `material.type` |
| Malzeme Grubu | Material Group | Grouping of materials | Canonical `material.group` |
| Ana Birim | Base Unit (of measure) | Piece, kg, metre… | Canonical `material.baseUnit` |
| Barkod | Barcode |  | — |
| Durum: Aktif / Pasif | Status: Active / Inactive |  | — (only `supplier.active`) |
| Cari Hesap (Cari Kart, Cari) | Account (business partner account) | Customer or vendor account in Turkish ERPs | Canonical `supplier` (vendor side only); template object `suppliers` |
| Ambar | Warehouse |  | — |
| Stok Miktarı / Mevcut Stok | On-hand Stock | Quantity physically in stock | — |
| Rezerve Miktar / Rezerve Stok | Reserved Quantity | Stock allocated to demand | — |
| Kullanılabilir Stok (Serbest Stok, Satılabilir Stok, Kullanılabilir Miktar) | Available Stock | On-hand − reserved (tenants may refine) | — |
| Kalite kontrol bekleyen stok | Stock pending quality inspection | | — |
| Kritik Stok | Critical Stock | Tenant-defined condition (e.g. below minimum level) | — |
| Kullanılabilir Bütçe | Available Budget | Total budget − actual spend − open commitments | — |
| Bütçe Aşımı | Budget Overrun | Request amount > available budget | — |
| Onay / Onay Akışı | Approval / Approval Workflow |  | Template object `approval-tasks`; `Services/PurchaseApprovalRuntimeService.cs`; workflow approval nodes |
| Teknik Servis | Technical Service (field service) | App for service and maintenance | — |
| Envanter / Üretim / Satış | Inventory / Production / Sales | Other business domains | — |
| Marka, Model, Standart Garanti Süresi, Bakım Periyodu, Teknik Özellikler | Brand, Model, Standard Warranty Period, Maintenance Interval, Technical Specifications | Material fields added for Technical Service (example) | — |
| Firma / İşletme | Company / Business Unit | Organizational levels used in permissions (Logo: firma, işletme) | — (caution: in Portal, `Company` means the **tenant**, not an ERP firm) |
| Lokasyon / Departman | Location / Department | Permission dimensions | Template object `departments`; not a permission dimension |

## Platform terms

| Turkish | English term | Meaning | Code name |
|---|---|---|---|
| Ortak Veri Modeli, Canonical Model | Canonical Model | ERP-independent common data model shared by apps | `Api/UppaFederation.Integrations.Contracts/canonical-models.v1.json`, `CanonicalModelCatalogV1` (in `CanonicalModelsV1.cs`); versions in `builders.CanonicalModelCatalogVersion` |
| Veri Eşleştirme / Alan Eşleştirme | Field Mapping | Canonical field ↔ ERP field | `TenantTableMapping` (source field → `CanonicalEntityKey`/`CanonicalFieldKey`) |
| Veri Dönüşümü | Value Transformation | Type, format and value conversion (e.g. 0/1 ↔ Active/Inactive) | `TenantTableMapping.TransformationJson` = `{"valueMap":{…}}` |
| Kayıt Eşleştirme / ERP Kayıt Referansı | Record Mapping / External Reference | Platform record ↔ ERP record | — (branch `feature/logo-b2b-v2`: `OperationDefinition.ExternalIdFields`) |
| Veri Sahipliği | Data Ownership | Which system masters data, exchange direction | — |
| Standart İşlem | Standard Operation | ERP-independent operation (e.g. create purchase order) | — (operations are free-form per tenant in `TenantIntegrationConfiguration.ConfigurationJson.operations`) |
| Entegrasyon (ve Veri Eşleştirme) Katmanı | Integration Layer | Where mappings and ERP-specific operations live | `UppaFederation.IntegrationsApi` (`integrations-service`) |
| ERP Bağlantı Tanımı | ERP Connection Definition | Endpoint and credentials of a tenant's ERP | `TenantIntegrationConfiguration` (per tenant and app) |
| Anlamsal Katman, Semantic Layer | Semantic Layer | Business meaning of data and links to calculations and rules | Concept rule/calculation in `UppaFederation.BusinessVocabulary` (validated, not executed) |
| İş Kavramı | Business Concept | A defined business notion (e.g. Late Order) | `BusinessConceptDefinition` |
| İş Sözlüğü, Business Vocabulary | Business Vocabulary | Terms, abbreviations and synonyms mapped to concepts | `BusinessVocabularyDocument` (system) + `TenantBusinessVocabularyDocument` (tenant overlay) |
| İş İlişkisi | Business Relationship | Relationship between business concepts | — |
| Hesaplama Tanımı / Formula Engine | Calculation / Formula Engine | Central calculation definitions | Field `formula` config (`Services/FormRuntimeService.cs:78-93`); `BusinessValueExpression` (not executed) |
| İş Kuralı / Business Rules | Business Rule | Conditions, checks and decision rules | `BuilderRule` + `BuilderRuleVersion` (`Services/RulesRuntimeService.cs`) |
| Yönetim Ekranları | Admin Screens | Screens to manage business knowledge | Builder pages `business-vocabulary`, canonical model catalog |
| Müşteriye özel tanım | Tenant-specific definition | Customer's own fields, terms, rules; isolated per tenant | TBD |
| Kurum / Müşteri (tenant) | Tenant | A customer organization on the SaaS platform | Portal `Company` / `PortalTenant`; Builders `Tenant` |
| MaliAdaptör ("Mali") | MaliAdaptör | Logo integration middleware deployed at the customer; reads Logo with SQL, writes with REST. Uppa's Logo path (decided 2026-12-10) | Branch `feature/logo-b2b-v2`: definition `logo-b2b@1.0` |
| Intent (sorgulama amacı) | Intent | A supported user question mapped to one approved query or function (MVP-14) | — |
| Ürünleştirme | Productization | Packaging, versioning and licensing an app as a product | — |
| Uygulama şablonu | App Template | Reusable app package | `BuilderTemplate` / `BuilderTemplateRelease`; DesignerStudio `.anttemplate` package |

## ERP identifiers seen in sources (examples only)

| Identifier | System | Meaning |
|---|---|---|
| `LG_ITEMS.CODE`, `.NAME`, `.CARDTYPE`, `.STGRPCODE` | Logo Tiger | Material code, name, card type, group code |
| `LG_UNITSETL.CODE` | Logo Tiger | Unit code |
| `MARA.MATNR`, `.MTART`, `.MEINS`, `.MATKL` | SAP | Material number, type, base unit, group |
| `MAKT.MAKTX` | SAP | Material description |
