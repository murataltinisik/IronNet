---
type: llm
---

Passes when: endpoints are added with api.injectEndpoints in src/api/endpoints/products.ts (list
taking page/size and optional filter/sort, with cache tags); a page component and a route are
added; a NAV entry in src/app/nav.ts carries the permission Products.List; every text is in both
src/i18n/tr.ts and en.ts (menu label nav.<key>); buttons for create/update/delete are shown only
with the matching Products.* permission. Fails if texts are hard-coded.
