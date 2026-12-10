---
title: Requirements — Product Vision and Platform Approach (PV)
status: draft
owner: TBD
last_verified: 2026-12-08
sources:
  - confluence: 1703937 (v2)   # 01. Ürün Vizyonumuz ve Hedefimiz
requirements: [PV-01, PV-02, PV-03, PV-04, PV-05, PV-06, PV-07, PV-08, PV-09, PV-10, PV-11, PV-12, PV-13]
---

# Product Vision and Platform Approach (PV)

The platform is an AI-native, ERP-independent, low-code platform for building enterprise applications. Its differentiator is not fast app building alone, but productized apps that share one data and knowledge base and survive an ERP change. These requirements come from the vision page; most are detailed further in [canonical-model.md](canonical-model.md) (CM) and [semantic-layer.md](semantic-layer.md) (SL).

The vision page sets no phases. Phase 1 scope is defined on the CM and SL pages; see the **Related** line of each requirement.

## Product goals (context, not requirements)

| Area | Intended benefit |
|---|---|
| ERP independence | Customer's software investment survives an ERP change |
| Productized apps | Less repeated project and development cost |
| Shared data and business knowledge | No re-creating the same definitions for every new app |
| Customer independence | Less dependency on the vendor's development team |
| AI | AI works on the customer's own business knowledge and rules |
| Deployment | New apps go live faster and cheaper |
| Maintenance | Central updates lower maintenance cost |

Competitive references (from the source): Appian (overall platform, shared use of data from many systems), Kuika (AI-native app building, micro apps, ready ERP integrations, productized apps — named the strongest local competitor), Microsoft Power Platform (common data model), Palantir Foundry (business objects and relationships made usable by AI), Mendix and OutSystems (enterprise development, reuse).

## App independence and shared assets

### PV-01 — Platform scope
- **Statement:** The platform shall provide an AI-native, ERP-independent, low-code infrastructure for building different kinds of enterprise applications. BPM is one capability of the platform, not its core.
- **Why:** The target is a general enterprise application platform able to compete globally, not another local BPM product.
- **Acceptance criteria (proposed):**
  - At least two different app types (e.g. Purchasing and CRM) can be built on the same platform without platform code changes specific to either app.
- **Phase:** Vision
- **Maturity:** guideline
- **Source:** 1703937 v2, §1.2

### PV-02 — Apps are packaged, versioned and licensed independently
- **Statement:** Apps built on the platform (Purchasing, CRM, B2B, Technical Service, …) shall be packaged, versioned and licensed independently, and offered as templates.
- **Why:** Productized apps reduce repeated project work.
- **Acceptance criteria (proposed):**
  - An app can be exported/installed as a versioned package.
  - A tenant's license can enable one app without enabling the others.
  - An app can be published as a template and instantiated for a new tenant.
- **Phase:** Vision
- **Maturity:** guideline
- **Source:** 1703937 v2, §1.2
- **Related:** PV-03, PV-05

### PV-03 — Apps are deployed separately or together
- **Statement:** A customer shall be able to deploy apps one by one or together, according to their needs.
- **Acceptance criteria (proposed):**
  - Installing Purchasing alone works; adding CRM later reuses Purchasing's shared definitions instead of duplicating them.
- **Phase:** Vision
- **Maturity:** guideline
- **Source:** 1703937 v2, §1.2

### PV-04 — Apps reuse shared platform assets
- **Statement:** While productized independently, apps shall use the shared data model, services, integrations, business rules and calculation definitions of the platform.
- **Acceptance criteria (proposed):**
  - An app's design references shared definitions by ID; it does not copy them.
- **Phase:** Vision
- **Maturity:** guideline
- **Source:** 1703937 v2, §1.2
- **Related:** CM-01, CM-10, SL-03, SL-09

### PV-05 — Central updates keep customer customizations
- **Statement:** App updates shall be managed centrally, and customer-specific definitions shall be preserved through updates.
- **Acceptance criteria (proposed):**
  - Upgrading an app to a new version keeps the tenant's custom fields, terms, formulas and rules, and reports any conflict.
- **Phase:** Vision
- **Maturity:** guideline
- **Source:** 1703937 v2, §1.2
- **Related:** PV-11, CM-20

### PV-06 — A change in one app does not break others
- **Statement:** A change made in one app shall affect other apps as little as possible. Shared definitions (e.g. the material card created for Purchasing) shall be usable by Inventory and Production; a new app shall not need to re-create existing shared data and business definitions.
- **Acceptance criteria (proposed):**
  - Adding a field to a shared definition for one app does not require changes or redeployment of other apps that use it.
- **Phase:** Vision
- **Maturity:** guideline
- **Source:** 1703937 v2, §1.2
- **Related:** CM-01, CM-03, CM-17

## ERP independence

### PV-07 — Apps do not depend on an ERP's data structures or processing methods
- **Statement:** Apps built on the platform shall not depend on the data structures or processing methods of any ERP system.
- **Phase:** Vision — detailed in CM
- **Maturity:** guideline
- **Source:** 1703937 v2, §1.2
- **Related:** CM-11, CM-13

### PV-08 — ERP integration is managed centrally
- **Statement:** ERP connections, data mappings, transformations and ERP-specific operations shall be managed centrally.
- **Phase:** Vision — detailed in CM
- **Maturity:** guideline
- **Source:** 1703937 v2, §1.2
- **Related:** CM-04, CM-05, CM-10, CM-12

### PV-09 — A new ERP integration is available to all apps
- **Statement:** When a new ERP integration is built, all relevant apps shall be able to use it.
- **Phase:** Vision — detailed in CM
- **Maturity:** guideline
- **Source:** 1703937 v2, §1.2
- **Related:** CM-13

### PV-10 — An ERP change preserves apps and data
- **Statement:** If a customer changes ERP, existing apps, processes, historical records, business rules and business knowledge shall be preserved as far as possible. The migration shall mainly consist of adapting central integration definitions and data/operation mappings. Example: a customer using Purchasing, CRM and Technical Service with Logo ERP moves to SAP without three separate re-development projects.
- **Phase:** Vision — detailed in CM (architecture foundation in P1)
- **Maturity:** guideline
- **Source:** 1703937 v2, §1.2
- **Related:** CM-14, CM-15, CM-16

## Customer-specific definitions and extensibility

### PV-11 — Customers extend standard definitions themselves
- **Statement:** Authorized customer users and technical teams shall be able, through admin screens, to: define customer-specific data fields and business concepts; define company-specific business and calculation rules; define company-specific terminology and link it to existing data fields; manage these definitions and make them usable by AI.
- **Why:** The customer should manage its own business knowledge and teach the AI its terminology and way of working, instead of only using ready apps.
- **Phase:** Vision — detailed in CM-19 and SL-16, SL-18
- **Maturity:** guideline
- **Source:** 1703937 v2, §1.2
- **Related:** CM-19, SL-06, SL-11, SL-16, SL-18

### PV-12 — Customer-specific definitions are isolated
- **Statement:** Customer-specific definitions shall not affect other customers or the platform's standard structure.
- **Acceptance criteria (proposed):**
  - A definition created by tenant A is invisible to tenant B and does not change the standard definition.
- **Phase:** Vision
- **Maturity:** guideline
- **Source:** 1703937 v2, §1.2
- **Related:** CM-19, SL-04, SL-16

### PV-13 — Customer needs are met without new development where possible
- **Statement:** Customer-specific needs shall be met, as far as possible, without new software development.
- **Phase:** Vision
- **Maturity:** guideline
- **Source:** 1703937 v2, §1.2
