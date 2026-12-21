# Blueprints

Starting points for `/ironnet:system`: the entities a kind of system usually needs, the IronNet packages that fit,
and the questions only the user can answer. A blueprint is a first draft of the plan, not the plan: the user's goal
and what makes their system different change it. Everything listed under "Template" already exists in a project made
from the Web API template (`template-features.md`) and is not planned again.

Template (every system): users, registration, login, 2FA, password reset, sessions and devices, roles, permissions,
user permissions, API keys, audit logs, logs, login history, IP blacklist, backups, user settings and metadata.

Names below are entity names (singular); fields are the ones nearly every such system has.

## E-commerce (single seller)

- **Catalog:** `Category` (Name, Slug unique, ParentId, SortOrder, IsActive), `Brand`, `Product` (Name, Slug unique,
  Description, Price `Money`, VatRate, Sku unique, StockQuantity, IsActive, CategoryId, BrandId), `ProductImage`
  (files: `/ironnet:add-storage`, thumbnails: IronNet.Imaging), `ProductVariant` (Sku, Price, Stock, options) when there are
  sizes/colours, `ProductAttribute`.
- **Customers:** the template's users are the customers; `Address` (per user, `PerUser`), `Favorite`.
- **Cart and order:** `Cart`/`CartItem` (or a client-side cart and a priced quote endpoint), `Order` (Number gap-free,
  Status enum: Pending → Paid → Preparing → Shipped → Delivered / Cancelled / Returned, totals in `Money`,
  ShippingAddress snapshot), `OrderItem` (product snapshot: name, price, VAT at order time), `Coupon`, `Return`.
  Status moves: `/ironnet:workflow Order`.
- **Payments:** `/ironnet:add-payments` (iyzico, PayTR, Stripe), verified callback, refunds (`examples/payment.md`).
- **Shipping:** `/ironnet:add-cargo` (Yurtiçi, Aras, MNG, Sürat) with a tracking job (`examples/cargo.md`).
- **Invoices:** `/ironnet:add-einvoice` (e-Arşiv for consumers, e-Fatura for companies, `examples/e-invoice.md`).
- **Other:** product search (`/ironnet:search Product`), order mails (`/ironnet:mail-template OrderConfirmed`),
  notifications, reviews (`/ironnet:add-comments Product`), stock import/export (`/ironnet:import-export Product`),
  sales report (`/ironnet:add-report`).
- **Roles:** `CATALOG_MANAGER`, `ORDER_MANAGER`, `CUSTOMER` (customers see only their own orders and addresses).
- **Ask:** stock reserved at checkout or at payment; guest checkout; returns window and who pays return shipping;
  variants; one currency or several; which payment and cargo providers; individual and/or company customers
  (e-Arşiv / e-Fatura); campaigns (coupons, cart discounts); the public storefront (their own front end).

## Marketplace (many sellers)

E-commerce, plus: `Seller` (company, VKN, IBAN, commission rate, Status: Applied → Approved / Rejected / Suspended,
approval with `/ironnet:workflow Seller`), products and orders owned by a seller (`SELLER` role sees only its own rows),
an order split into per-seller shipments, `Payout` (seller earnings minus commission, a recurring job), seller
documents (`/ironnet:add-storage`). Ask: commission model, who ships, payout schedule, seller approval rules,
whether sellers have their own panel (Client with the `SELLER` role) or a separate front end. Consider
`/ironnet:multi-tenant` only when sellers need fully separated data.

## Booking and appointments

`Service` (Name, Duration, Price), `Staff` (or `Resource`: room, table, vehicle), `WorkingHours`, `TimeOff`,
`Appointment` (Start, End, Status: Requested → Confirmed → Completed / Cancelled / NoShow; overlap check in rules),
`Customer` (template users or a separate entity for walk-ins). Reminders with a job and notifications (SMS:
`/ironnet:add-notifications`), deposits with `/ironnet:add-payments`. Ask: overlap rules, cancellation window, deposits,
time zones, whether customers book themselves.

## SaaS (subscriptions)

`Organization` (tenant) with members and invitations, `/ironnet:multi-tenant`, plans and quotas with
`/ironnet:add-billing` (`examples/plans-quotas.md`), recurring payments, usage counters, feature flags
(`/ironnet:feature-flag`), outgoing webhooks (`/ironnet:webhook out`), API keys from the template. Ask: per-seat or
per-plan pricing, trial, what each plan limits, data separation, the product's own domain entities.

## CRM / sales

`Company`, `Contact`, `Lead` (Status workflow), `Deal` (Stage, Amount `Money`, ExpectedClose), `Activity` (call,
meeting, task with a due date), `Note`/attachments (`/ironnet:add-comments`), reminders (job + notifications),
import from Excel (`/ironnet:import-export`), pipeline report. Rows per owner (`PerUser`) with a manager role that
sees all. Ask: pipeline stages, who sees whose records, mail integration.

## Learning platform (LMS)

`Course` (Title, Slug, Price, IsPublished), `Section`, `Lesson` (video/file via `/ironnet:add-storage`, Duration),
`Enrollment` (per user), `Progress`, `Quiz`/`Question`/`Answer`, `Certificate` (PDF with IronNet.Documents),
payments for paid courses, `INSTRUCTOR` role owning its courses. Ask: free or paid, instructors or a single
publisher, video hosting, certificates.

## Inventory and warehouse

`Warehouse`, `Location`, `Product`/`Sku`, `StockMovement` (In/Out/Transfer/Adjustment, never edited: corrections are
new movements), `Supplier`, `PurchaseOrder` (workflow), `StockCount`, low-stock alerts (job + notifications),
barcode fields, Excel import/export, e-İrsaliye for shipments (`/ironnet:add-einvoice`). Ask: lots/serial numbers,
FIFO/average cost, multi-warehouse transfers.

## Content site / blog / CMS

`Page`, `Post` (Title, Slug unique, Body, Status: Draft → Review → Published, PublishAt for a scheduled job),
`Category`, `Tag` (n-n), `Media` (`/ironnet:add-storage`, IronNet.Imaging), comments with moderation, search,
anonymous read endpoints with response caching, translations (`/ironnet:add-language`). Ask: editorial roles and
review, languages, comments.

## Help desk / ticketing

`Ticket` (Number, Subject, Priority, Status workflow, AssigneeId, SLA due dates), `TicketMessage` (attachments),
`Category`, `CannedReply`, SLA job and notifications, mail-in (`/ironnet:webhook in` from the mail provider), AI
answers from help pages (`/ironnet:add-ai`, `examples/ai.md`). Ask: channels (mail, form, chat), SLA rules, customer
portal.

## Something else

Build the plan from the user's answers with the same shape: the domain's nouns become entities, their life cycles
become workflows, "who may do what" becomes roles and permissions, anything timed becomes a job, anything outside
becomes a package or a webhook. Say which parts are guesses.
