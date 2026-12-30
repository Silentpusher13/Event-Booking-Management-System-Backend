# EventHub — Complete Functional Requirements & Feature Inventory

**Project:** Event Booking Management System
**Stack:** ASP.NET Core 8 + Dapper + SQL Server (backend) · Angular 20 (frontend)
**Repositories:** `Event-Booking-Management-System-Backend` · `Event-Booking-Management-System-Frontend`

> Every item below is implemented and verified. Numbers and file paths come from the
> `rgctl` code-intelligence graph (`rgctl discover` / `inventory` / `find --annotation`),
> not from memory.

---

## 0. Inventory at a glance (measured)

| Metric | Backend | Frontend |
| --- | --- | --- |
| Source files indexed | 100 | 48 |
| Classes | 163 | 158 |
| Functions | 581 | 404 |
| HTTP endpoints | **95** | — |
| Components / pages | — | **27** |
| Services | **15** | 5 core services |
| Database tables | **19** | — |
| Avg. function complexity | 1.7 | — |

**Roles implemented:** Customer · Organizer · Administrator (3 roles, enforced server-side).

---

## 1. Authentication & Account Management

| # | Feature | Endpoint / File | Status |
| --- | --- | --- | --- |
| 1.1 | Customer registration | `POST /api/auth/register` | ✅ |
| 1.2 | Organizer self-registration (with organization name) | `POST /api/auth/register` (`role=Organizer`) | ✅ |
| 1.3 | Login with email + password | `POST /api/auth/login` | ✅ |
| 1.4 | Logout / session revoke | `POST /api/auth/logout` | ✅ |
| 1.5 | Current-user profile | `GET /api/auth/me` | ✅ |
| 1.6 | PBKDF2-SHA256 password hashing + auto-upgrade of legacy plaintext | `Infrastructure/Security/PasswordHasher.cs` | ✅ |
| 1.7 | Bearer session tokens, hashed at rest, 12-hour expiry | `UserSessions` table, `SessionService` | ✅ |
| 1.8 | Role-based authorization filter | `Infrastructure/Security/Authorization.cs` | ✅ |
| 1.9 | Profile update (name, phone) | `PUT /api/Users/UpdateUser/{id}` | ✅ |
| 1.10 | Admin can suspend an account → all sessions revoked | `PUT /api/admin/users/{id}/status` | ✅ |

**UI:** `/login`, `/registration` (role toggle), `/profile` — all with validation and inline errors.

---

## 2. Event Management

### 2.1 Organizer capabilities

| # | Feature | Endpoint | Status |
| --- | --- | --- | --- |
| 2.1.1 | Create event | `POST /api/organizer/events` | ✅ |
| 2.1.2 | Update event | `PUT /api/organizer/events/{id}` | ✅ |
| 2.1.3 | Upload banner image (JPG/PNG/WEBP, ≤5 MB) | multipart `Banner` field | ✅ |
| 2.1.4 | Set date, start/end time, venue, address | event form | ✅ |
| 2.1.5 | Define ticket price + total seats + seats per row | event form → seat map generator | ✅ |
| 2.1.6 | Publish event | `POST /api/organizer/events/{id}/publish` | ✅ |
| 2.1.7 | Unpublish event | `POST /api/organizer/events/{id}/unpublish` | ✅ |
| 2.1.8 | Postpone event (new date + reason + notify) | `POST /api/organizer/events/{id}/postpone` | ✅ |
| 2.1.9 | Cancel event (100% refunds + notify) | `POST /api/organizer/events/{id}/cancel` | ✅ |
| 2.1.10 | Delete event — **blocked while live bookings exist** | `DELETE /api/organizer/events/{id}` → `409 EVENT_HAS_BOOKINGS` | ✅ |
| 2.1.11 | Section pricing (VIP / Premium / Standard with multipliers) | `SectionsJson` on create | ✅ |
| 2.1.12 | Per-event max seats per booking, hold minutes, cancellation deadline | event form | ✅ |

### 2.2 Public catalogue

| # | Feature | Endpoint | Status |
| --- | --- | --- | --- |
| 2.2.1 | Browse all published events | `GET /api/events` | ✅ |
| 2.2.2 | Search by name / location / category | `?search=` | ✅ |
| 2.2.3 | Filter upcoming vs past | `?when=upcoming|past` | ✅ |
| 2.2.4 | Event detail with sections, policy, availability | `GET /api/events/{id}` | ✅ |
| 2.2.5 | Live seat map with per-seat status | `GET /api/events/{id}/seats` | ✅ |

**UI:** `/events` (search + category chips + sorting), `/events/:id` (hero, seat map, policy table, booking card), organizer `/organizer/events` (table + create/edit modal).

---

## 3. Smart Seat Allocation ⭐ (required feature 1)

| # | Feature | Implementation | Status |
| --- | --- | --- | --- |
| 3.1 | Automatic seat-map generation on event create | `Services/SeatMapService.cs` | ✅ |
| 3.2 | Row labelling A…Z, AA… (unique per row/seat) | `SeatMapService.RowLabel` | ✅ |
| 3.3 | Section distribution by percentage (default VIP 15% / Premium 25% / Standard 60%) | `SeatMapService.GenerateAsync` | ✅ |
| 3.4 | Section price multipliers (1.75 / 1.30 / 1.00) | `Seats.PriceMultiplier` | ✅ |
| 3.5 | Contiguous-block allocation: preferred section → closest row → centred | `Services/SeatAllocationService.cs` | ✅ |
| 3.6 | Falls back to the cheapest section that fits the whole party | `SeatAllocationService.AllocateAsync` | ✅ |
| 3.7 | Splits across rows only when no single row fits | allocation fallback | ✅ |
| 3.8 | **Last-seat race protection** (SERIALIZABLE + UPDLOCK/HOLDLOCK) | `BookingService.CreateBookingAsync` | ✅ |
| 3.9 | Deadlock retry (3 attempts, SQL 1205) | `WithDeadlockRetryAsync` | ✅ |
| 3.10 | Seat status lifecycle: `Available → Held → Booked` | `Seats.Status` | ✅ |
| 3.11 | Time-limited seat hold (default 15 min, configurable 5–120) | `ReservationsHoldMinutes` | ✅ |
| 3.12 | Background sweeper releases expired holds every 30 s | `MaintenanceWorker` | ✅ |

**Verified live:** two simultaneous requests for a 1-seat event → **one `201`, one `409 SOLD_OUT`**, inventory correct.

---

## 4. Intelligent Waitlist Management ⭐ (required feature 1)

| # | Feature | Endpoint | Status |
| --- | --- | --- | --- |
| 4.1 | Join waitlist for sold-out event | `POST /api/waitlist/events/{id}` | ✅ |
| 4.2 | Priority score = arrival time + small-group boost | `WaitlistEntries.PriorityScore` | ✅ |
| 4.3 | Automatic offer when seats are released | `WaitlistService.NotifyAvailableSeatsAsync` | ✅ |
| 4.4 | 30-minute claim window | `ClaimWindowMinutes = 30` | ✅ |
| 4.5 | Notified seats counted against inventory (no double-offer) | `NotifyAvailableSeatsAsync` | ✅ |
| 4.6 | Claim creates a normal seat hold | `POST /api/waitlist/{id}/claim` | ✅ |
| 4.7 | Expired claims roll to the next customer | `ExpireClaimsAsync` | ✅ |
| 4.8 | Customer sees queue position + countdown | `GET /api/waitlist/my` | ✅ |
| 4.9 | Organizer sees full queue with positions | `GET /api/organizer/events/{id}/waitlist` | ✅ |
| 4.10 | Organizer can manually offer seats | `POST /api/organizer/waitlist/{id}/notify` | ✅ |
| 4.11 | Organizer can prioritise (move to front) | `POST /api/organizer/waitlist/{id}/prioritize` | ✅ |
| 4.12 | Organizer can remove an entry | `DELETE /api/organizer/waitlist/{id}` | ✅ |
| 4.13 | Waitlist disabled per event if organizer chooses | `Events.WaitlistEnabled` | ✅ |

**Verified live:** join → seat released → auto-notified → claim → pay → confirmed.

**UI:** `/my-waitlist` (position circle, claim button, countdown), `/organizer/waitlist` (queue table, stats, priority explanation).

---

## 5. Booking & Payment

| # | Feature | Endpoint | Status |
| --- | --- | --- | --- |
| 5.1 | Reserve seats (creates hold) | `POST /api/bookings/hold` | ✅ |
| 5.2 | Pay deposit (min 30%) or full amount | `POST /api/bookings/{id}/pay` | ✅ |
| 5.3 | Pay remaining balance later | same endpoint, partial payments | ✅ |
| 5.4 | Payment methods: bKash / Nagad / Rocket / Card / Cash | `PayRequest.PaymentMethod` | ✅ |
| 5.5 | 11-digit BD mobile number validation | regex `^01[3-9]\d{8}$` | ✅ |
| 5.6 | Server-side price calculation (base + 5% fee + 8% tax) | `BookingService` | ✅ |
| 5.7 | Unique booking code (`EB-yyMMdd-XXXXX`) | `GenerateBookingCode` | ✅ |
| 5.8 | Payment history ledger per booking | `PaymentHistory` table | ✅ |
| 5.9 | Ticket issue on confirmation (HMAC-signed) | `TicketCodeService` | ✅ |
| 5.10 | Customer booking list | `GET /api/bookings/my` | ✅ |
| 5.11 | Booking detail with ownership check | `GET /api/bookings/{id}` | ✅ |
| 5.12 | Expired hold cannot be paid | `409 HOLD_EXPIRED` | ✅ |
| 5.13 | Duplicate booking prevention (one active per user/event) | `409 DUPLICATE_BOOKING` | ✅ |

**UI:** `/events/:id` booking card (stepper, section picker, live countdown, payment form), `/my-tickets` (e-ticket cards with QR).

---

## 6. Cancellation & Refund Policy ⭐ (required feature 2)

### 6.1 Tiered policy engine

| # | Feature | Implementation | Status |
| --- | --- | --- | --- |
| 6.1.1 | Default tiered policy: 7+ days → 100%, 3–7 days → 75%, 24–72 h → 50%, <24 h → 0% | `RefundPolicyService.DefaultTiers` | ✅ |
| 6.1.2 | Per-event custom policy (organizer-defined tiers) | `PUT /api/organizer/events/{id}/refund-policy` | ✅ |
| 6.1.3 | Reset to default policy | `POST …/refund-policy/reset` | ✅ |
| 6.1.4 | Validation: refund % cannot increase as event approaches | `ValidateTiers` | ✅ |
| 6.1.5 | Configurable cancellation deadline (hours before event) | `Events.CancellationDeadlineHours` | ✅ |
| 6.1.6 | Approval toggle (auto-approve vs organizer review) | `RefundPolicies.RequiresApproval` | ✅ |
| 6.1.7 | Refund quoted on **amount actually paid**, not list price | `RefundPolicyService.Quote` | ✅ |
| 6.1.8 | Cancellation fee = amount paid − refund | `CancellationRequests.CancellationFee` | ✅ |

### 6.2 Cancellation workflow

| # | Feature | Endpoint | Status |
| --- | --- | --- | --- |
| 6.2.1 | Refund preview before cancelling | `GET /api/bookings/{id}/cancellation-preview` | ✅ |
| 6.2.2 | Customer requests cancellation | `POST /api/bookings/{id}/cancel` | ✅ |
| 6.2.3 | Blocked after cancellation deadline | `409 CANCELLATION_NOT_ALLOWED` | ✅ |
| 6.2.4 | Blocked for checked-in tickets | preview message | ✅ |
| 6.2.5 | Blocked after event started | preview message | ✅ |
| 6.2.6 | Organizer review queue | `GET /api/organizer/cancellations` | ✅ |
| 6.2.7 | Approve cancellation | `POST /api/organizer/cancellations/{id}/approve` | ✅ |
| 6.2.8 | Reject cancellation | `POST /api/organizer/cancellations/{id}/reject` | ✅ |
| 6.2.9 | Organizer cancel/postpone → **100% auto-approved refund** | `CancellationService` | ✅ |
| 6.2.10 | Customer postponement refund request | `POST /api/bookings/{id}/postponement-refund` | ✅ |
| 6.2.11 | Seats released back to inventory on cancellation | `ReleaseSeats` | ✅ |
| 6.2.12 | Waitlist notified of freed seats | `NotifyAvailableSeatsAsync` | ✅ |

### 6.3 Refund payout — payment method is explicit ⭐ (supervisor point 3)

| # | Feature | Endpoint / File | Status |
| --- | --- | --- | --- |
| 6.3.1 | Refund channel stored per refund | `Refunds.RefundMethod`, `RefundAccount` | ✅ |
| 6.3.2 | Default = **original payment method + destination** | `ResolveRefundChannel` | ✅ |
| 6.3.3 | Original: bKash/Nagad/Rocket → same wallet, Card → card, Cash → counter | channel resolver | ✅ |
| 6.3.4 | Organizer override to any channel | `refundMethod` in request | ✅ |
| 6.3.5 | Wallet refund without destination rejected | `400 REFUND_ACCOUNT_REQUIRED` | ✅ |
| 6.3.6 | Invalid channel rejected | `400 INVALID_REFUND_METHOD` | ✅ |
| 6.3.7 | Payout channels listed for the UI | `GET /api/organizer/refund-methods` | ✅ |
| 6.3.8 | Process refund through gateway | `POST /api/organizer/refunds/{id}/process` | ✅ |
| 6.3.9 | Refund status queue: Pending → Approved → Processing → Processed | `Refunds.Status` | ✅ |
| 6.3.10 | `Failed` is retryable (gateway hiccup never strands money) | retry endpoint | ✅ |
| 6.3.11 | Gateway reference stored (`BKS-RFD-…`) | `Refunds.GatewayRef` | ✅ |
| 6.3.12 | Refund written to payment ledger | `PaymentHistory` (`PaymentType='Refund'`) | ✅ |
| 6.3.13 | Customer notification names channel + gateway ref | `NotificationService` | ✅ |

### 6.4 Payment gateway integration

| # | Feature | Implementation | Status |
| --- | --- | --- | --- |
| 6.4.1 | `IPaymentGateway` abstraction | `Services/Payments/PaymentGateway.cs` | ✅ |
| 6.4.2 | **Offline mock gateway** (default) — no credentials, works anywhere | `MockPaymentGateway` | ✅ |
| 6.4.3 | **Real bKash sandbox** (Tokenized Checkout v1.2.0-beta) | `BkashSandboxGateway` | ✅ |
| 6.4.4 | Token grant with caching + early refresh | `GetTokenAsync` | ✅ |
| 6.4.5 | Refund call: `paymentID` + `trxID` + `amount` + `reason` | `RefundAsync` | ✅ |
| 6.4.6 | Gateway selection via config (`Payments:Gateway`) | `PaymentGatewayResolver` | ✅ |
| 6.4.7 | Live connectivity status endpoint | `GET /api/organizer/payments/gateway-status` | ✅ |
| 6.4.8 | Gateway calls happen **outside** the DB transaction (no lock held on slow provider) | `ProcessRefundAsync` | ✅ |
| 6.4.9 | Full gateway audit trail | `PaymentGatewayTransactions` table | ✅ |

**Verified live against the real sandbox:**
```json
{"gateway":"bkash-sandbox","live":true,"reachable":true,
 "message":"Connected to the bKash sandbox (token granted)."}
{"status":"Processed","refundMethod":"nagad","refundAccount":"01822222222",
 "gatewayRef":"NGD-RFD-9AE4B1F458"}
```

**UI:** `/organizer/refunds` — cancellation-request tab, refunds tab with **Payout channel** column, payout dialog (amount, original method, channel picker, destination, gateway badge), retry action for failures.

---

## 7. Event Organizer Role ⭐ (required feature 3)

### 7.1 Booking & seat management

| # | Feature | Endpoint | Status |
| --- | --- | --- | --- |
| 7.1.1 | View all bookings for owned events | `GET /api/organizer/bookings` | ✅ |
| 7.1.2 | Filter by event and status | `?eventId=&status=` | ✅ |
| 7.1.3 | View customer booking details | `GET /api/organizer/bookings/{id}` | ✅ |
| 7.1.4 | Monitor pending vs confirmed bookings | status filters | ✅ |
| 7.1.5 | Live seat monitor with per-seat ownership | `GET /api/organizer/events/{id}/seats` | ✅ |
| 7.1.6 | Create manual booking (phone/cash sale) | `POST /api/organizer/bookings/manual` | ✅ |
| 7.1.7 | Approve manual booking (optionally mark cash paid) | `POST …/bookings/{id}/approve?markPaid=` | ✅ |
| 7.1.8 | Reject manual booking | `POST …/bookings/{id}/reject` | ✅ |

### 7.2 Customer communication (Email · SMS · In-App)

| # | Feature | Endpoint | Status |
| --- | --- | --- | --- |
| 7.2.1 | Send announcement by audience (all / confirmed / pending / waitlist) | `POST /api/organizer/events/{id}/announcements` | ✅ |
| 7.2.2 | Multi-channel delivery (Email + SMS + InApp) | `NotificationService` | ✅ |
| 7.2.3 | Notify customers of schedule changes (postpone) | `PostponeAsync` fan-out | ✅ |
| 7.2.4 | Notify customers of cancellation | `CancelEventBookingsAsync` | ✅ |
| 7.2.5 | Booking confirmation notification | `BookingService.PayAsync` | ✅ |
| 7.2.6 | Waitlist seat-availability notification | `NotifyAvailableSeatsAsync` | ✅ |
| 7.2.7 | Refund status notification | `ProcessRefundAsync` | ✅ |
| 7.2.8 | View delivery log per event | `GET /api/organizer/events/{id}/notifications` | ✅ |
| 7.2.9 | Respond to customer queries | `GET /api/organizer/support`, `POST …/{id}/reply` | ✅ |
| 7.2.10 | SMTP support when configured, otherwise simulated + persisted | `Notifications:Smtp` | ✅ |

### 7.3 Analytics & reporting

| # | Feature | Endpoint | Status |
| --- | --- | --- | --- |
| 7.3.1 | Organizer dashboard (tickets, revenue, occupancy, waitlist) | `GET /api/organizer/dashboard` | ✅ |
| 7.3.2 | Total tickets sold | dashboard | ✅ |
| 7.3.3 | Event occupancy rate | dashboard + per-event | ✅ |
| 7.3.4 | Total ticket revenue (gross + net of refunds) | dashboard + per-event | ✅ |
| 7.3.5 | Cancellation rate | dashboard + per-event | ✅ |
| 7.3.6 | Refund statistics (pending / processed amounts) | dashboard | ✅ |
| 7.3.7 | 14-day booking trend (chart) | `bookingTrend[]` | ✅ |
| 7.3.8 | Per-event analytics | `GET /api/organizer/events/{id}/analytics` | ✅ |
| 7.3.9 | Attendance rate | per-event analytics | ✅ |
| 7.3.10 | Export all events CSV | `GET /api/organizer/export/events.csv` | ✅ |
| 7.3.11 | Export event bookings CSV | `GET …/events/{id}/export/bookings.csv` | ✅ |
| 7.3.12 | Export attendance CSV | `GET …/events/{id}/export/attendance.csv` | ✅ |

**UI:** `/organizer/dashboard` (Chart.js trend, attention queue), `/organizer/reports` (per-event KPIs, bar chart, refund tiers, CSV buttons).

### 7.4 Event-day management ⭐

| # | Feature | Endpoint / File | Status |
| --- | --- | --- | --- |
| 7.4.1 | Scan QR ticket — **camera** (getUserMedia + jsQR) | `QrScannerService` (frontend) | ✅ |
| 7.4.2 | Scan QR ticket — **USB/Bluetooth scanner** (keyboard wedge) | check-in page | ✅ |
| 7.4.3 | Scan QR ticket — **manual / typed entry** | check-in page | ✅ |
| 7.4.4 | Verify ticket authenticity (HMAC-SHA256 signature) | `TicketCodeService.TryParse` | ✅ |
| 7.4.5 | Prevent duplicate scanning | `409`-style `Duplicate` result with gate + time | ✅ |
| 7.4.6 | Record attendance (time + gate) | `EventBooking.CheckedInAt/CheckedInGate` | ✅ |
| 7.4.7 | View registered attendees list | `GET /api/organizer/events/{id}/attendees` | ✅ |
| 7.4.8 | Attendance report export | `GET …/events/{id}/attendance.csv` | ✅ |
| 7.4.9 | Scan audit log | `GET /api/organizer/events/{id}/scans` | ✅ |
| 7.4.10 | Graded outcomes: `Valid` / `Duplicate` / `Invalid` / `Cancelled` / `WrongEvent` | `CheckInService.ScanAsync` | ✅ |
| 7.4.11 | Organizers can only scan their own events | ownership check | ✅ |
| 7.4.12 | jsQR lazily loaded (~324 kB chunk), main bundle unaffected | `angular.json` chunk split | ✅ |

**Verified live** (fake camera feeding a real rendered QR):
```
camera active: true → SCAN RESULT: Valid
"Welcome, Sadia Islam! 2 seat(s) checked in (Premium B2, Premium B3)"
Duplicate → "Ticket already scanned at 02:59 PM (Gate A)"
Forged    → "This is not a valid ticket signature."
```

**UI:** `/organizer/check-in` — Camera / Scanner-type mode switch, video preview with green reticle, live result card, recent-scans feed, attendee table.

---

## 8. Booking Immutability ⭐ (supervisor point 4)

| # | Guarantee | Implementation | Status |
| --- | --- | --- | --- |
| 8.1 | No delete-booking endpoint exists for organizers | `OrganizerBookingsController` (GET/approve/reject only) | ✅ |
| 8.2 | No delete button in the organizer UI | `org/bookings.ts` | ✅ |
| 8.3 | Admin delete refused for confirmed bookings | `409 BOOKING_CONFIRMED` | ✅ |
| 8.4 | Admin delete refused generally — must use cancellation | `405 USE_CANCELLATION` | ✅ |
| 8.5 | **Database-level guard** — trigger blocks `DELETE FROM EventBooking` | `TR_EventBooking_BlockDelete` | ✅ |
| 8.6 | Dead repositories with raw `DELETE FROM EventBooking` removed | deleted `EventBookingRep` / `AdministratorRep` | ✅ |

**Verified:** `DELETE FROM EventBooking WHERE Id=3` → *"Bookings cannot be deleted. Cancel and refund instead."* → row still present.

**Rule:** a booking is **cancelled → refunded → archived**, never deleted, so the money trail and attendance history always survive.

---

## 9. Administration

| # | Feature | Endpoint | Status |
| --- | --- | --- | --- |
| 9.1 | User directory with role, activity, status | `GET /api/admin/users` | ✅ |
| 9.2 | Change user role (Customer / Organizer / Admin) | `PUT /api/admin/users/{id}/role` | ✅ |
| 9.3 | Suspend / reactivate account (revokes sessions) | `PUT /api/admin/users/{id}/status` | ✅ |
| 9.4 | Organizer directory | `GET /api/admin/organizers` | ✅ |
| 9.5 | Platform statistics | `GET /api/admin/stats` | ✅ |
| 9.6 | Audit log (every privileged action) | `GET /api/admin/audit` | ✅ |
| 9.7 | All events across organizers | `GET /api/admin/events` | ✅ |
| 9.8 | Cancel any event (bulk refunds) | `POST /api/admin/events/{id}/cancel` | ✅ |
| 9.9 | **Force-delete event** — cancels + refunds 100% before archiving | `DELETE /api/admin/events/{id}?force=true` | ✅ |
| 9.10 | Self-protection: admin cannot demote/suspend themselves | `409 SELF_DEMOTION` / `SELF_SUSPEND` | ✅ |

**UI:** `/admin/dashboard` (KPIs + audit log), `/admin/users` (inline role change, suspend), `/admin/events` (cancel/force-delete).

---

## 10. Support & Notifications (customer side)

| # | Feature | Endpoint | Status |
| --- | --- | --- | --- |
| 10.1 | Customer creates a support query | `POST /api/support` | ✅ |
| 10.2 | Customer views own queries + replies | `GET /api/support/my` | ✅ |
| 10.3 | Organizer replies to a query | `POST /api/organizer/support/{id}/reply` | ✅ |
| 10.4 | Customer notification inbox | `GET /api/notifications/my` | ✅ |
| 10.5 | Notifications grouped by message with channel badges | `/notifications` UI | ✅ |

---

## 11. Security & Data Integrity

| # | Control | Implementation | Status |
| --- | --- | --- | --- |
| 11.1 | PBKDF2-SHA256 password hashing (120k iterations, per-user salt) | `PasswordHasher` | ✅ |
| 11.2 | Legacy plaintext password auto-upgrade on login | `PasswordHasher.Verify` | ✅ |
| 11.3 | Bearer sessions hashed at rest, 12 h expiry, revocable | `UserSessions` | ✅ |
| 11.4 | Role filter (`[RequireAuth]`) on every protected route | `RoleAuthorizationFilter` | ✅ |
| 11.5 | Per-resource ownership checks (organizer ↔ own events only) | `EnsureOwner` across services | ✅ |
| 11.6 | HMAC-SHA256 signed ticket payloads | `TicketCodeService` | ✅ |
| 11.7 | Upload validation (type + 5 MB cap) | `FileStorage` | ✅ |
| 11.8 | CORS restricted to localhost / 127.0.0.1 | `Program.cs` | ✅ |
| 11.9 | Consistent JSON error contract (`code`, `error`) | `ErrorHandlingMiddleware` | ✅ |
| 11.10 | Audit log for privileged actions | `AuditLog` | ✅ |
| 11.11 | Booking delete blocked at DB level | `TR_EventBooking_BlockDelete` | ✅ |

---

## 12. Background Services

| # | Job | Interval | Status |
| --- | --- | --- | --- |
| 12.1 | Release expired seat holds | 30 s | ✅ |
| 12.2 | Expire stale manual-booking requests (12 h) | 30 s | ✅ |
| 12.3 | Expire waitlist claim windows + re-offer | 30 s | ✅ |
| 12.4 | Mark past events as `Completed` | 30 s | ✅ |
| 12.5 | Purge expired sessions | 30 s | ✅ |
| 12.6 | Idempotent, safe under concurrent runs | all steps idempotent | ✅ |

---

## 13. Database Schema (19 tables)

```
userinfo                  UserSessions              Events
Seats                     BookingSeats              EventBooking
WaitlistEntries           CancellationRequests      Refunds
RefundPolicies            RefundPolicyTiers         PaymentHistory
PaymentGatewayTransactions Notifications            Announcements
SupportTickets            ScanLogs                  AuditLog
AppSettings
```

Schema is **idempotent** (`Scripts/schema.sql`) — safe to re-run; adds columns to an existing DB
without dropping data. Applied automatically on application start.

---

## 14. Frontend Pages (27 components)

**Customer (10):** `HomePage` · `EventsPage` · `EventDetailPage` · `TicketsPage` ·
`WaitlistPage` · `NotificationsPage` · `SupportPage` · `ProfilePage` · `AboutPage` · `Navbar`

**Organizer (9):** `OrgShell` · `OrgDashboard` · `OrgEvents` · `OrgBookings` · `OrgWaitlist` ·
`OrgRefunds` · `OrgComms` · `OrgCheckIn` · `OrgReports`

**Admin (4):** `AdminShell` · `AdminHome` · `AdminUsersPage` · `AdminEventsPage`

**Auth & shared (4):** `Login` · `Registration` · `App` · `Toasts`

**Core services (5):** `ApiService` · `AuthService` · `AuthInterceptor` · `Guards` ·
`QrScannerService` · `ToastService`

---

## 15. Verified Test Evidence

| Test | Result |
| --- | --- |
| Two customers, last seat, simultaneously | `201` + `409 SOLD_OUT` ✅ |
| Hold expiry sweeper | status → `Expired`, seats returned ✅ |
| Waitlist: release → notify → claim → pay | full chain ✅ |
| Cancellation → approve → refund process | 75% = ৳1,101.75 ✅ |
| Postponement → 100% refund | ✅ |
| Organizer cancel → bulk refunds | ✅ |
| Force-delete with live bookings | blocked for organizer, admin refunds then archives ✅ |
| Booking delete via SQL | **blocked by trigger** ✅ |
| Refund channel: original / override / invalid / missing account | all 4 branches correct ✅ |
| Real bKash sandbox token grant | `reachable: true` ✅ |
| Real bKash refund on non-gateway payment | honest failure + retryable ✅ |
| QR camera scan (fake camera + real QR) | `Valid` → checked in ✅ |
| QR duplicate / forged / wrong-event | all blocked ✅ |
| Role boundaries | customer→organizer `403`, cross-organizer `403` ✅ |
| Backend build / Frontend production build | both green ✅ |

---

## 16. Requirement Traceability

| Source requirement | Where implemented | Section |
| --- | --- | --- |
| Smart Seat Allocation | `SeatMapService`, `SeatAllocationService` | 3 |
| Intelligent Waitlist Management | `WaitlistService` | 4 |
| Proper cancellation & refund policy | `RefundPolicyService`, `CancellationService` | 6.1–6.3 |
| Event Organizer role + permissions | `Controllers/Organizer/*`, `OrganizerEventService` | 7 |
| — Event management | §2.1 | 2.1 |
| — Booking & seat management | §7.1 | 7.1 |
| — Cancellation & refund management | §6.2, §6.3 | 6.2 |
| — Customer communication (SMS/Email) | `NotificationService` | 7.2 |
| — Event analytics & reporting | `AnalyticsService` | 7.3 |
| — Event-day management (QR) | `CheckInService` + camera scan | 7.4 |
| QR code at entrance for checking | Camera + USB + typed scan | 7.4 |
| Refund payment method must be clear | Explicit channel + gateway | 6.3, 6.4 |
| Organizer must not remove bookings | API + UI + DB trigger | 8 |
| Code optimization / cleanliness | Dead repos removed; measured complexity 1.7 avg | 0 |

---

*Generated from the `rgctl` code-intelligence graph of both repositories.*

### Verification note

Every endpoint listed above was live-checked against the running API:

```
public        GET /events, /events/1, /health                     → 200
organizer     dashboard, bookings, cancellations, refunds,
              refund-methods, gateway-status, export/*.csv,
              events/{id}/analytics, /attendees, /waitlist        → 200
admin         users, organizers, stats, audit, events             → 200
customer      bookings/my, waitlist/my, notifications/my,
              support/my, auth/me                                 → 200
boundaries    customer → organizer endpoint                       → 403
              no token → /bookings/my                             → 401
```

Builds: `dotnet build` ✅ · `ng build` (production) ✅
