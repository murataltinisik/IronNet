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
  `hasNext`, `items`. List endpoints take `PageArgs` (`page`, `size`). The API also accepts
  `?filter=&sort=` (see `data.md`). Add `filter`/`sort` to the endpoint's arguments when a screen
  needs them.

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
   import type { Guid, PageArgs, Paginate, ProductItem, CreateProductRequest } from '../types'

   // ProductsController.
   export const productsApi = api.injectEndpoints({
     endpoints: (b) => ({
       getProducts: b.query<Paginate<ProductItem>, PageArgs>({ query: ({ page, size }) => `/products/page/${page}/size/${size}`, providesTags: ['Product'] }),
       createProduct: b.mutation<ProductItem, CreateProductRequest>({ query: (body) => ({ url: '/products', method: 'POST', body }), invalidatesTags: ['Product'] }),
       deleteProduct: b.mutation<void, Guid>({ query: (id) => ({ url: `/products/${id}`, method: 'DELETE' }), invalidatesTags: ['Product'] }),
       restoreProduct: b.mutation<ProductItem, Guid>({ query: (id) => ({ url: `/products/${id}/restore`, method: 'PATCH' }), invalidatesTags: ['Product'] })
     })
   })
   export const { useGetProductsQuery, useCreateProductMutation, useDeleteProductMutation, useRestoreProductMutation } = productsApi
   ```
   Add `'Product'` to `TAGS` in `src/api/api.ts`.
3. **Page** `src/pages/ProductsPage.tsx`, shaped like `BlacklistPage.tsx`: `PageHeader` with a
   "new" button behind `useCan`, `DataTable` with `usePaging()`, `FormModal` for create/edit, delete
   with undo.
4. **Menu:** an entry in `NAV` (`src/app/nav.ts`):
   `{ path: '/products', label: 'nav.products', icon: CubeIcon, group: 'data', need: { roles: ROLES.SASM, permission: 'Products.View' } }`.
5. **Route:** a lazy import and `'/products': ProductsPage` in `PAGES` (`src/App.tsx`).
6. **Texts** in `tr.ts` and `en.ts`: `nav.products`, `pages.products`, and the page's own keys.

A file that Studio synced starts with `// Synced from <Plural>Controller by IronNet Studio`. Edit it
freely. A later sync only adds endpoints that are missing, so keep the file and its export names.
Changes to the backend do not touch the client by themselves: sync (or add the screen) after the
API part is done.
