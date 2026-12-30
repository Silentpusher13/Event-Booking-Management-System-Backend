# EventHub — Event Booking Management System (Backend)

A full-stack event booking platform: customers browse events, reserve real seats with a timed
hold, pay, join an intelligent waiting list and request refunds; organizers create and publish
events, manage inventory, approve cancellations, communicate with customers, scan QR tickets at
the gate and export reports; administrators manage roles and can force-cancel/refund an event.

This repository contains the ASP.NET Core 8 Web API. The Angular 20 frontend lives next to it in
`../Event-Booking-Management-System-Frontend`.

---

## 1. Stack

| Layer | Technology |
| --- | --- |
| API | ASP.NET Core 8, controllers, Swagger |
| Data access | Dapper + `Microsoft.Data.SqlClient` (SQL Server 2019/2022) |
| Auth | Opaque bearer sessions stored hashed in `UserSessions`, PBKDF2-SHA256 passwords |
| Background work | `MaintenanceWorker` (hold expiry, waitlist offers, event completion) every 30 s |
| Frontend | Angular 20 standalone components, Bootstrap 5, Chart.js, QRCode |
| Notifications | Email/SMS/in-app outbox; SMTP optional, simulated by default |

---

## 2. Run it

### 2.1 SQL Server

Use Docker (recommended):

```bash
cd Event-Booking-Management-System-Backend
docker compose up -d
```

This exposes `127.0.0.1:1433` with the SA password `Ebms!Passw0rd2026`, timezone `Asia/Dhaka`
and a named volume so data survives container restarts. The compose file pins **SQL Server 2019**
because the `2022-latest` image failed to start on this host (`sqlservr.sfp` invalid); change the
image if your environment runs 2022 fine.

The Development profile uses Windows Authentication with the local SQL Server instance (`Server=.`).
To use Docker or another SQL Server, update `EventManagement` in the active settings file
(`appsettings.Development.json` for Development, otherwise `appsettings.json`) or set the
`ConnectionStrings__EventManagement` environment variable.

### 2.2 API

```bash
dotnet run --project EventBookingManagementSystem.csproj --urls http://0.0.0.0:5019
```

On first start the app:

1. creates the `EventManagement` database if it does not exist,
2. applies `Scripts/schema.sql` (idempotent),
3. seeds demo accounts, events, seat maps, bookings, a processed refund and a waiting list.

Swagger: <http://localhost:5019/swagger>  
Health: <http://localhost:5019/api/health>

.NET 8 runtime is required (`dotnet --list-runtimes` must show `Microsoft.AspNetCore.App 8.x`).

### 2.3 Frontend

```bash
cd ../Event-Booking-Management-System-Frontend
npm install
npx ng serve --port 4200
```

Open <http://localhost:4200>. The frontend derives the API URL from the current hostname and
port **5019**, so `localhost`, `127.0.0.1` and LAN access all work without edits.

### 2.4 Demo accounts

| Role | Email | Password |
| --- | --- | --- |
| Customer | `customer@eventhub.test` | `Customer@123` |
| Customer 2 | `customer2@eventhub.test` | `Customer@123` |
| Organizer (Rhythm Events) | `organizer@eventhub.test` | `Organizer@123` |
| Organizer (Dhaka Live) | `organizer2@eventhub.test` | `Organizer@123` |
| Administrator | `admin@eventhub.test` | `Admin@123` |

Additional seeded customers (`customer3` … `customer8`) use `Customer@123`.

To reset the demo dataset:

```bash
docker exec ebms-sql /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa \
  -P 'Ebms!Passw0rd2026' -C -Q "DROP DATABASE EventManagement"
```

Restart the API and the schema + seed run again.

---

## 3. The business rules (answers to the seven questions)

### 3.1 Can two customers book the last available seat at the same time?

**No.** Reserving seats runs inside a `SERIALIZABLE` transaction that locks the event row and the
candidate seat rows with `UPDLOCK, HOLDLOCK`. The first transaction sets the seat to `Held` and
commits; the second waits, re-reads inventory and either gets different seats or a `409 SOLD_OUT`
response. Deadlocks (1205) are retried up to three times.

Verified live with two parallel requests for a one-seat event: **exactly one `201`, one `409`**.

### 3.2 How long should a seat remain reserved while payment is pending?

A configurable per-event hold: **15 minutes by default** (`ReservationHoldMinutes`, organizer
editable, 5–120). `MaintenanceWorker` expires overdue holds every 30 seconds, returns the seats to
inventory and offers them to the waiting list. The booking becomes `Expired`; an unpaid customer
can no longer pay it.

### 3.3 Can a customer cancel after paying?

**Yes**, until the event's online cancellation deadline (`CancellationDeadlineHours`, default 2 h
before the event). Checked-in tickets and events that already started cannot be cancelled. The
refund is calculated automatically from the event's tiered policy and reviewed by the organizer
(unless the policy is configured to auto-approve).

### 3.4 Do cancellation charges depend on the time remaining?

**Yes.** The default policy applies the refund percentage to the amount actually paid:

| Window | Refund |
| --- | --- |
| 7+ days (168 h) before | 100% |
| 3–7 days (72 h) before | 75% |
| 24–72 hours before | 50% |
| under 24 hours | 0% |

Organizers can create a per-event policy with their own tiers. Validation enforces that the refund
percentage cannot increase as the event gets closer. The difference between the amount paid and
the refund is stored as the cancellation fee.

### 3.5 What happens if the event is postponed or cancelled by the organizer?

* **Postponed** — the event keeps its bookings, the old date is stored in `PostponedFromDate`,
  and every confirmed customer and waiting-list member is notified by email, SMS and in-app.
  Tickets remain valid for the new date, and a customer can request a **100% refund** instead.
* **Cancelled** — every active booking is cancelled, seats are blocked, a **100% refund is
  created and approved automatically**, notifications go out and the waiting list is closed.
  An administrator can force-delete a cancelled event; the force path runs the same cancellation
  and refund logic before archiving.

### 3.6 How should refunds be calculated and approved?

Refund = `amountPaid × refundPercent`. It moves through
`Pending → Approved / Rejected → Processing → Processed` (with `Failed` as a retryable state for
gateway errors), and an audit row is written at each step.

**The payout channel is explicit, not implied.** Choosing *Original payment method* sends the money
back through the exact wallet/card the customer paid with:

| Paid with | Refund channel | Destination |
| --- | --- | --- |
| bKash / Nagad / Rocket | same wallet | the number used to pay |
| Card | card | card last 4 digits |
| Cash | cash at counter | no destination needed |

An organizer can override the channel (e.g. refund a bKash payment as cash at the counter), and
the API refuses a wallet refund without a destination account. Every refund stores `RefundMethod`,
`RefundAccount`, `GatewayName`, `GatewayRef` and `GatewayStatus`, and the customer notification
names the wallet and gateway reference.
Organizers review requests for their own events; administrators can review any request. A refund
must be approved before payout can be processed. Customers see the amount, percentage, fee,
status and transaction reference. Payments/refunds are **simulated** in this demo, so
"processing" writes a reference (`RFD-…`) rather than calling a gateway.

### 3.7 Can an administrator delete an event that already has confirmed bookings?

**No, not silently.** `DELETE /api/organizer/events/{id}` returns `409 EVENT_HAS_BOOKINGS` while
live bookings exist. An administrator may call `DELETE /api/admin/events/{id}?force=true`; the
system first cancels the event, refunds every affected customer at 100%, notifies them, and only
then soft-deletes the event (`IsDeleted = 1`). The audit log records the action.

---

## 4. Implemented feature set

### Smart Seat Allocation

* The organizer sets total seats, seats per row and optional section percentages/multipliers
  (default VIP 15% ×1.75, Premium 25% ×1.30, Standard 60% ×1.00).
* A seat map is generated on event creation: rows A, B, C… with unique `(event, row, seat)` seats.
* Allocation scores contiguous runs per row: preferred section first, then row proximity to the
  stage, then centring in the row. Without a preference it allocates from the cheapest section
  that can fit the whole party, so the advertised "from" price matches the charge.
* Splitting across rows is used only when no single row can fit the party.
* Seat prices use the section multiplier; service fee (5%) and tax (8%) are added server-side.

### Intelligent Waitlist Management

* Join is offered when the event is sold out / has fewer seats than requested.
* Priority = arrival time plus a small boost for smaller parties; organizers can manually move a
  customer to the front.
* When seats are released, the highest-priority waiting customers are offered seats for a
  **30-minute claim window**. Already-offered seats are counted against inventory so the same
  seat is never promised twice.
* Claiming creates a normal seat hold; unclaimed offers expire and roll to the next customer.
* Organizers can view positions, manually offer, prioritise or remove entries.

### Event Organizer role

Permissions are enforced by `[RequireAuth("Organizer", "Admin")]` filters plus per-resource
ownership checks (an organizer can only touch their own events).

* **Event management** — create, edit, banner upload, date/time/venue, ticket price, capacity and
  seat map, publish/unpublish, postpone, cancel, delete (blocked with live bookings), per-event
  refund policy.
* **Booking and seat management** — all bookings for owned events, filters, customer details,
  pending/confirmed monitoring, manual booking requests, approve/reject (optionally mark cash
  paid), live seat monitor with per-section counts and per-seat ownership.
* **Cancellation and refund management** — policy editor (tiers, approval toggle), cancellation
  deadline, review queue, approve/reject, refund processing queue.
* **Customer communication** — announcements by audience (all / confirmed / pending / waiting
  list) over Email/SMS/InApp, schedule-change and cancellation notices, booking notifications,
  waitlist offers, support-ticket replies. Email uses SMTP when configured; otherwise every
  message is persisted and logged ("simulated") and still appears in the customer inbox.
* **Analytics and reporting** — tickets sold, occupancy, revenue (gross/net), cancellation rate,
  refund statistics, 14-day booking trend, event health, CSV export of events, bookings and
  attendance.
* **Event-day management** — HMAC-signed QR ticket validation, duplicate-scan prevention, correct
  gate/time logging, attendee list and attendance CSV.

  Three ways to scan, all feeding the same verified endpoint:
  1. **Camera** — `getUserMedia` + `jsQR` decode in the browser, works on any phone/tablet at the
     gate. The decoder is a lazily loaded chunk (~324 kB) so the main bundle is unaffected.
  2. **USB/Bluetooth scanner** — keyboard-wedge scanners type the code and press Enter.
  3. **Manual entry** — paste or type the ticket code.

  Outcomes are graded, not binary: `Valid`, `Duplicate` (already scanned, with gate and time),
  `Invalid` (bad signature / unknown), `Cancelled`, `WrongEvent`.

### Administration

* User directory with role changes (Customer/Organizer/Admin), suspension and session revocation.
* Platform statistics, audit log, all events, force cancel/delete with refunds.

### Security

* PBKDF2-SHA256 password hashing with transparent upgrade of legacy plaintext rows.
* Bearer sessions (12 h, hashed tokens, revocable), role filters, per-event ownership checks.
* Uploaded banners limited to JPG/PNG/WEBP ≤ 5 MB.
* Ticket payloads are HMAC-SHA256 signed; forged codes are rejected before a DB lookup.
* CORS restricted to localhost/127.0.0.1 origins.
* Bookings are **immutable by design**: there is no delete-booking endpoint, and a database
  trigger (`TR_EventBooking_BlockDelete`) rejects `DELETE FROM EventBooking` even from a stray
  script. Bookings are cancelled → refunded → archived so the money trail always survives.

---

## 5. API map (selected)

| Method & path | Purpose |
| --- | --- |
| `POST /api/auth/login`, `/register`, `/logout`, `GET /me` | Authentication |
| `GET /api/events`, `/events/{id}`, `/events/{id}/seats` | Public catalogue and seat map |
| `POST /api/bookings/hold` | Reserve seats (serializable transaction) |
| `POST /api/bookings/{id}/pay` | Deposit or full payment, ticket issue |
| `GET /api/bookings/my`, `/bookings/{id}` | Customer bookings |
| `GET /api/bookings/{id}/cancellation-preview` | Refund quote before cancelling |
| `POST /api/bookings/{id}/cancel` | Cancellation request |
| `POST /api/waitlist/events/{id}`, `/waitlist/{id}/claim` | Waiting list |
| `GET/POST /api/organizer/events…` | Organizer event CRUD, publish/postpone/cancel |
| `GET /api/organizer/bookings`, `POST …/approve|reject` | Booking management |
| `GET /api/organizer/cancellations`, `/refunds`, `POST …/process` | Refund workflow |
| `GET /api/organizer/refund-methods` | Payout channels available for a refund |
| `GET /api/organizer/payments/gateway-status` | Active gateway + sandbox connectivity |
| `POST /api/organizer/events/{id}/announcements` | Customer communication |
| `POST /api/organizer/checkin/scan` | QR check-in (camera, USB scanner or typed code) |
| `GET /api/organizer/dashboard`, `/events/{id}/analytics`, `…/export/*.csv` | Reporting |
| `GET/PUT /api/admin/users…`, `/admin/stats`, `/admin/audit` | Administration |

Full interactive documentation is available at `/swagger`.

---

## 6. Solution structure

```
Controllers/            Auth, public events, bookings, waitlist, organizer, admin, support
Services/               Booking, cancellation/refund, seat map/allocation, waitlist, check-in,
                        analytics, notifications, maintenance worker, admin, auth
Infrastructure/         Schema initializer + demo seeder, middleware, auth filters, file storage
DBContext/              Dapper connection factory
Scripts/schema.sql      Idempotent schema (extends the original tables)
Models/                 API contracts and Dapper row types
wwwroot/images/events/  Uploaded event banners
docker-compose.yml      Local SQL Server 2019
```

---

## 7. Verification performed

* `dotnet build EventBookingManagementSystem.sln` — succeeds.
* Parallel last-seat booking — one success, one `409 SOLD_OUT`, inventory correct.
* Hold expiry worker — booking moved to `Expired`, seats released.
* Waitlist release → notification → claim → payment.
* Cancellation request → organizer approval → refund processing.
* Postponement → 100% refund; organizer cancellation → bulk refunds.
* Force delete with live bookings — blocked for organizers, admin path refunds before archiving.
* QR scan: valid, duplicate and forged codes handled correctly; attendance recorded.
* Role boundaries: customer → organizer endpoint `403`; organizer → other organizer's event `403`.
* Playwright walkthrough of the storefront, booking, tickets, organizer console and admin console;
  screenshots in `../ebms-shots/` (generated during development).

---

## 7a. Payment & refund gateway

Two gateways share one `IPaymentGateway` contract, selected by `Payments:Gateway`:

| Value | Behaviour |
| --- | --- |
| `mock` *(default)* | Offline simulation. No network, no credentials. Produces realistic references (`BKS-RFD-…`, `NGD-RFD-…`, `CSH-RFD-…`). Works on any machine, offline. |
| `bkash-sandbox` | **Real** bKash Tokenized Checkout v1.2.0-beta sandbox: grant token → `payment/refund`. Requires the original bKash `paymentID` + `trxID`. |

The default is `mock` so the project runs for anyone who clones it. To demo against the real
sandbox:

```bash
export Payments__Gateway=bkash-sandbox
export Payments__Bkash__Username=sandboxTokenizedUser02
export Payments__Bkash__Password='sandboxTokenizedUser02@12345'
export Payments__Bkash__AppKey=4f6o0cjiki2rfm34kfdadl1eqq
export Payments__Bkash__AppSecret=2is7hdktrekvrbljjh44ll3d9l1dtjo4pasmjvs5vl5qr3fug4b
dotnet run
```

`GET /api/organizer/payments/gateway-status` reports which gateway is active and whether the
sandbox token grant succeeded — useful evidence during a demo.

**Honesty rule:** bKash can only refund a transaction bKash actually processed. If a booking was
not paid through the gateway, the live refund fails with a clear message ("this booking was not
paid through the bKash gateway…"), the refund is marked `Failed`, and the organizer can switch to
the original channel and retry. No fake success is ever reported.

## 8. Configuration notes / limitations

* Time is stored in the server's local timezone (`Asia/Dhaka` in the compose file) so organizer
  input, `GETDATE()` and the API process agree. For multi-timezone production use UTC end-to-end.
* Payments, SMS and email are simulated by default. Set `Payments:Gateway=bkash-sandbox` plus
  `Payments:Bkash:*` for a real sandbox refund call, and `Notifications:Smtp:*` for real email.
* Ticket signing key: `Tickets:SigningKey` (change in production).
* The seeded customers and demo data are development-only; change the SA password and demo
  credentials before deploying.
* Camera-based QR scanning is not built in; the scan field accepts any USB/Bluetooth scanner
  (keyboard wedge), which is the standard setup for gate hardware.
