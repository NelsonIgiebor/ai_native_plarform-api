# Published application runtime mapping

This directory is a local snapshot of the Admin template used as a design and component reference. Builder remains the source of truth for published app data, identity, and access.

| Published experience | Builder runtime source |
| --- | --- |
| App name, logo, theme, and shell settings | Published application bundle and `ThemeJson` |
| Navigation labels, routes, and active state | Published menu/module bundle filtered by `runtimeNavigationTree` and application permissions |
| Dashboard and page layout | Published screen `DefinitionJson`, rendered by `PageTreeRuntimeComponent` |
| Metrics, charts, and tables | Registered runtime components backed by `ComponentDataSourceService` and tenant-scoped APIs |
| Forms and record actions | Published form/object definitions, `RuntimeFormComponent`, and API capability checks |
| User identity and application roles | Existing Builder authentication session and published-application session |

Only the layout and visual language are taken from this template. Its demo routes, static menu data, demo records, and auth guard are not used by published Builder applications. The production runtime continues to enforce authorization in Builder APIs; client-side menu filtering is presentation only.
