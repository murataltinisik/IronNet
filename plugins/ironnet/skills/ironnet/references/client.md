# The IronNet Client (admin panel)

React 19 + TypeScript + Redux Toolkit (RTK Query) + gold-ui-kit + Tailwind, built with Vite. It is
an admin panel with one screen for every controller of the Web API template. It lives in
`<Name>.Client`, inside the solution folder. Template repository: `murataltinisik/IronNet.Client`.

## How it talks to the API

- The browser calls `/api/v1/...` on its own origin. Vite forwards `/api` to `VITE_API_URL` (`.env`)
  in development and Nginx does it in production, so the API needs no CORS setup.
- `src/api/baseQuery.ts` sends the bearer token and `Accept-Language`. On 401 it exchanges the
  refresh token once (`/auth/refresh-token`, the API rotates it), with one refresh for all
  parallel requests, and resends the request. If the refresh fails, the user is signed out.
- JSON is camelCase and enums are numbers. The error body is PascalCase (`Message`, `Errors`),
  because IronNet's exception middleware writes it. Read errors with `errorText(error, fallback)`
  (`src/api/errors.ts`).
- Lists return `Paginate<T>`: `pageIndex`, `pageSize`, `totalItems`, `totalPages`, `hasPrev`,
  `hasNext`, `items`. List endpoints take `PageArgs` (`page`, `size`, optional `filter`, `sort`) and
  build their request with `listQuery('/products', args, extraParams?)` (`src/api/list.ts`), which
  adds `?filter=&sort=` only when they are set. Keep the path a plain string literal: Studio's client
  sync finds the routes the client already calls by it.

## Search, filter and sort

`usePaging(size, { search: [...] })` holds the page, the search term, the filter expression and the
sort, composes them into `args` for the query, and returns `table` to spread on `DataTable`:

```tsx
const paging = usePaging(20, { search: ['name', 'description'] })   // text fields only (contains)
const list = useGetProductsQuery(paging.args)
<DataTable data={list.data} loading={list.isFetching} error={list.error} {...paging.table}
  columns={[{ key: 'name', sort: 'name', title: t('fields.name') }, …]} />
```

- `search` names the list's QueryFields **text** fields; a term becomes
  `(name contains 'x' or description contains 'x')`. `contains` on numbers, dates or enums answers
  400, so leave those out. Without `search` the box only filters the rows on screen.
- `Column.sort` is the QueryFields name to sort by. Leave it out for computed columns and fields
  declared with `sort: false`.
- The "Filter" button takes a raw expression (`isActive eq true and createdAt ge '2026-01-01'`).
  Search and filter are ANDed. Every change goes back to page 1. A bad expression shows the API's
  400 message above the table.
- Text values in a filter are quoted with `quote(value)` (`usePaging.ts`), which doubles `'`.

## Layout

| Path | Holds |
|---|---|
| `src/api/api.ts` | `createApi` and `TAGS`, the cache tags. Every area adds endpoints with `api.injectEndpoints` |
| `src/api/endpoints/<area>.ts` | RTK Query endpoints, one file per area (`auth`, `users`, `access`, `metadata`, `system`, synced ones by controller) |
| `src/api/types.ts` | Request and response types, matching the API's DTOs |
| `src/auth/` | `authSlice` (tokens in localStorage, `signedIn` / `signedOut`), `jwt.ts` (roles and permissions read from the access token) |
| `src/app/nav.ts` | `NAV`: each page's path, menu label key, icon, group (`main`, `access`, `data`, `system`) and `need` (roles / permission). `ROLES.SA`, `SASM`, `SAUM` |
| `src/App.tsx` | `PAGES` (path → lazy page) and the routes. Every `NAV` entry is a route behind `<Guard need>` |
| `src/pages/` | Screens (`BlacklistPage.tsx` is the smallest complete one) |
| `src/components/` | `DataTable`, `FormModal`, `ConfirmModal`, `PageHeader`, `Panel`, `usePaging`, `UserPicker`, `PasswordField`, `EmptyState`, `Segmented` |
| `src/components/shell/` | The frame: sidebar or top menu, command palette (Ctrl/⌘ K), appearance customizer |
| `src/lib/` | `run` (await + toast), `format` (`formatDate`, `toIso`), `download` (authorized file downloads) |
| `src/i18n/tr.ts`, `en.ts` | Texts. `useT()` gives `t('group.key', { name })` with `{{name}}` placeholders |
| `deploy/`, `scripts/deploy.mjs` | `npm run deploy`: build, upload over SSH, Nginx site, optional Let's Encrypt |

## Rules

- **Permissions decide what is shown.** `need` in `NAV` and `useCan({ roles, permission })` on buttons
  must be the same roles and permission as the API's `[RequireRole]` / `[RequirePermission]` on that
  request. Then nobody sees a screen or button that would only answer 403.
- **Every text comes from `src/i18n`**, in both `tr.ts` and `en.ts`. Menu labels are `nav.<key>`,
  page descriptions `pages.<key>`, column names `fields.<name>` when shared, otherwise
  `<area>.<name>`. Reuse `common.*` (`new`, `delete`, `created`, `deleted`, `restored`, `failed`,
  `undo`…).
- **UI is gold-ui-kit** (`Button`, `Badge`, `Spinner`…) and the components above. Do not restyle
  gold-ui-kit components. Brand colours are `ink` and `mint` in `tailwind.config.js` plus gold-ui-kit's
  `primary` in `src/main.tsx`.
- **Mutations invalidate their tag** (`invalidatesTags: ['Product']`) and lists provide it
  (`providesTags`), so lists refresh by themselves. A new area adds its tag to `TAGS`.
- **Await mutations through `run`**: `run(create(body).unwrap(), t('common.created'), t('common.failed'))`
  shows the toast and returns `undefined` on failure. A delete passes an undo action that calls
  restore.
- `npm run build` (`tsc -b && vite build`) must pass.

## Adding a screen for a new API feature

IronNet Studio's "Sync client" writes all of this from the controllers. Without Studio, do the same:

1. **Types** in `src/api/types.ts`: `<E>Item` (the list DTO) and `Create<E>Request` / `Update<E>Request`.
2. **Endpoints** in `src/api/endpoints/<camelPlural>.ts`:
   ```ts
   import { api } from '../api'
   import { listQuery } from '../list'
   import type { Guid, PageArgs, Paginate, ProductItem, CreateProductRequest } from '../types'

   // ProductsController.
   export const productsApi = api.injectEndpoints({
     endpoints: (b) => ({
       getProducts: b.query<Paginate<ProductItem>, PageArgs>({ query: (args) => listQuery('/products', args), providesTags: ['Product'] }),
       createProduct: b.mutation<ProductItem, CreateProductRequest>({ query: (body) => ({ url: '/products', method: 'POST', body }), invalidatesTags: ['Product'] }),
       deleteProduct: b.mutation<void, Guid>({ query: (id) => ({ url: `/products/${id}`, method: 'DELETE' }), invalidatesTags: ['Product'] }),
       restoreProduct: b.mutation<ProductItem, Guid>({ query: (id) => ({ url: `/products/${id}/restore`, method: 'PATCH' }), invalidatesTags: ['Product'] })
     })
   })
   export const { useGetProductsQuery, useCreateProductMutation, useDeleteProductMutation, useRestoreProductMutation } = productsApi
   ```
   Add `'Product'` to `TAGS` in `src/api/api.ts`.
3. **Page** `src/pages/ProductsPage.tsx`, shaped like `BlacklistPage.tsx`: `PageHeader` with a
   "new" button behind `useCan`, `DataTable` with `usePaging(20, { search })` and `sort` on its
   columns, `FormModal` for create/edit, delete with undo.
4. **Menu:** an entry in `NAV` (`src/app/nav.ts`):
   `{ path: '/products', label: 'nav.products', icon: CubeIcon, group: 'data', need: { roles: ROLES.SASM, permission: 'Products.List' } }`.
5. **Route:** a lazy import and `'/products': ProductsPage` in `PAGES` (`src/App.tsx`).
6. **Texts** in `tr.ts` and `en.ts`: `nav.products`, `pages.products`, and the page's own keys.

**API in another repository.** The Client does not need the API next to it: `/ironnet:client-sync <GitHub URL |
folder | OpenAPI URL>` reads the controllers from there (a read-only shallow clone for a repository) and writes the
screens. `.ironnet/backend.json` in the Client remembers the source and the synced commit, so later syncs need no
argument and also report what changed in the API since then. An OpenAPI document lacks permissions, `QueryFields` and
validator rules, so the source code is preferred. `VITE_API_URL` still points at the running API.

A file that Studio synced starts with `// Synced from <Plural>Controller by IronNet Studio`. Edit it
freely. A later sync only adds endpoints that are missing, so keep the file and its export names.
Changes to the backend do not touch the client by themselves: sync (or add the screen) after the
API part is done.

<!-- Synced: TestAPI 7d1a4dd, Client 1ede66b -->
