/* ============================================================================
   Event Booking Management System - schema
   Target: Microsoft SQL Server 2019+
   The script is idempotent: it can be run against an existing database that
   was created by the original project (tables are extended, never dropped).
   ============================================================================ */

/* ------------------------------- users ---------------------------------- */
IF OBJECT_ID('userinfo', 'U') IS NULL
BEGIN
    CREATE TABLE userinfo
    (
        Id              INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_userinfo PRIMARY KEY,
        FullName        NVARCHAR(150)     NOT NULL,
        Email           NVARCHAR(255)     NOT NULL,
        Password        NVARCHAR(400)     NOT NULL,
        ConfirmPassword NVARCHAR(400)     NULL,
        usertype        NVARCHAR(30)      NOT NULL CONSTRAINT DF_userinfo_usertype DEFAULT 'Customer',
        Phone           NVARCHAR(20)      NULL,
        IsActive        BIT               NOT NULL CONSTRAINT DF_userinfo_active DEFAULT 1,
        OrganizationName NVARCHAR(200)    NULL,
        CreatedAt       DATETIME2(0)      NOT NULL CONSTRAINT DF_userinfo_created DEFAULT GETDATE()
    );
    CREATE UNIQUE INDEX UX_userinfo_Email ON userinfo (Email);
END
ELSE
BEGIN
    IF COL_LENGTH('userinfo', 'Phone') IS NULL ALTER TABLE userinfo ADD Phone NVARCHAR(20) NULL;
    IF COL_LENGTH('userinfo', 'IsActive') IS NULL ALTER TABLE userinfo ADD IsActive BIT NOT NULL CONSTRAINT DF_userinfo_active2 DEFAULT 1;
    IF COL_LENGTH('userinfo', 'OrganizationName') IS NULL ALTER TABLE userinfo ADD OrganizationName NVARCHAR(200) NULL;
    IF COL_LENGTH('userinfo', 'CreatedAt') IS NULL ALTER TABLE userinfo ADD CreatedAt DATETIME2(0) NOT NULL CONSTRAINT DF_userinfo_created2 DEFAULT GETDATE();
END

/* ------------------------------ sessions -------------------------------- */
IF OBJECT_ID('UserSessions', 'U') IS NULL
BEGIN
    CREATE TABLE UserSessions
    (
        SessionId   UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_UserSessions PRIMARY KEY,
        UserId      INT              NOT NULL,
        TokenHash   CHAR(64)         NOT NULL,
        CreatedAt   DATETIME2(0)     NOT NULL,
        ExpiresAt   DATETIME2(0)     NOT NULL,
        RevokedAt   DATETIME2(0)     NULL,
        IpAddress   NVARCHAR(64)     NULL,
        UserAgent   NVARCHAR(300)    NULL
    );
    CREATE UNIQUE INDEX UX_UserSessions_TokenHash ON UserSessions (TokenHash);
    CREATE INDEX IX_UserSessions_UserId ON UserSessions (UserId);
END

/* -------------------------- refund policies ----------------------------- */
IF OBJECT_ID('RefundPolicies', 'U') IS NULL
BEGIN
    CREATE TABLE RefundPolicies
    (
        PolicyId        INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_RefundPolicies PRIMARY KEY,
        EventId         INT               NULL,
        Name            NVARCHAR(150)     NOT NULL,
        Description     NVARCHAR(600)     NULL,
        RequiresApproval BIT              NOT NULL CONSTRAINT DF_RefundPolicies_approval DEFAULT 1,
        IsActive        BIT               NOT NULL CONSTRAINT DF_RefundPolicies_active DEFAULT 1,
        CreatedAt       DATETIME2(0)      NOT NULL CONSTRAINT DF_RefundPolicies_created DEFAULT GETDATE(),
        UpdatedAt       DATETIME2(0)      NULL
    );
END

IF OBJECT_ID('RefundPolicyTiers', 'U') IS NULL
BEGIN
    CREATE TABLE RefundPolicyTiers
    (
        TierId              INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_RefundPolicyTiers PRIMARY KEY,
        PolicyId            INT               NOT NULL,
        MinHoursBeforeEvent INT               NOT NULL,
        RefundPercent       INT               NOT NULL,
        CONSTRAINT FK_RefundPolicyTiers_Policy FOREIGN KEY (PolicyId) REFERENCES RefundPolicies (PolicyId)
    );
    CREATE INDEX IX_RefundPolicyTiers_Policy ON RefundPolicyTiers (PolicyId);
END

/* ------------------------------- events --------------------------------- */
IF OBJECT_ID('Events', 'U') IS NULL
BEGIN
    CREATE TABLE Events
    (
        EventId                  INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Events PRIMARY KEY,
        OrganizerId              INT               NULL,
        EventName                NVARCHAR(200)     NOT NULL,
        Description              NVARCHAR(MAX)     NULL,
        Category                 NVARCHAR(80)      NULL,
        EventDate                DATETIME2(0)      NOT NULL,
        EndDate                  DATETIME2(0)      NULL,
        DoorsOpenAt              DATETIME2(0)      NULL,
        Location                 NVARCHAR(250)     NOT NULL,
        Venue                    NVARCHAR(200)     NULL,
        Address                  NVARCHAR(300)     NULL,
        TicketPrice              DECIMAL(18,2)     NOT NULL,
        PhotoPath                NVARCHAR(300)     NULL,
        BannerPath               NVARCHAR(300)     NULL,
        Status                   NVARCHAR(20)      NOT NULL CONSTRAINT DF_Events_status DEFAULT 'Draft',
        TotalSeats               INT               NOT NULL CONSTRAINT DF_Events_seats DEFAULT 0,
        SeatsPerRow              INT               NOT NULL CONSTRAINT DF_Events_seatsrow DEFAULT 10,
        MaxSeatsPerBooking       INT               NOT NULL CONSTRAINT DF_Events_maxseats DEFAULT 6,
        ReservationHoldMinutes   INT               NOT NULL CONSTRAINT DF_Events_hold DEFAULT 15,
        WaitlistEnabled          BIT               NOT NULL CONSTRAINT DF_Events_waitlist DEFAULT 1,
        CancellationDeadlineHours INT              NOT NULL CONSTRAINT DF_Events_canceldeadline DEFAULT 2,
        RefundPolicyId           INT               NULL,
        PostponedFromDate        DATETIME2(0)      NULL,
        CancellationReason       NVARCHAR(600)     NULL,
        IsDeleted                BIT               NOT NULL CONSTRAINT DF_Events_deleted DEFAULT 0,
        PublishedAt              DATETIME2(0)      NULL,
        CreatedAt                DATETIME2(0)      NOT NULL CONSTRAINT DF_Events_created DEFAULT GETDATE(),
        UpdatedAt                DATETIME2(0)      NULL,
        CONSTRAINT FK_Events_Organizer FOREIGN KEY (OrganizerId) REFERENCES userinfo (Id)
    );
    CREATE INDEX IX_Events_Status ON Events (Status, EventDate);
    CREATE INDEX IX_Events_Organizer ON Events (OrganizerId);
END
ELSE
BEGIN
    IF COL_LENGTH('Events', 'OrganizerId') IS NULL ALTER TABLE Events ADD OrganizerId INT NULL;
    IF COL_LENGTH('Events', 'Category') IS NULL ALTER TABLE Events ADD Category NVARCHAR(80) NULL;
    IF COL_LENGTH('Events', 'EndDate') IS NULL ALTER TABLE Events ADD EndDate DATETIME2(0) NULL;
    IF COL_LENGTH('Events', 'DoorsOpenAt') IS NULL ALTER TABLE Events ADD DoorsOpenAt DATETIME2(0) NULL;
    IF COL_LENGTH('Events', 'Venue') IS NULL ALTER TABLE Events ADD Venue NVARCHAR(200) NULL;
    IF COL_LENGTH('Events', 'Address') IS NULL ALTER TABLE Events ADD Address NVARCHAR(300) NULL;
    IF COL_LENGTH('Events', 'BannerPath') IS NULL ALTER TABLE Events ADD BannerPath NVARCHAR(300) NULL;
    IF COL_LENGTH('Events', 'Status') IS NULL ALTER TABLE Events ADD Status NVARCHAR(20) NOT NULL CONSTRAINT DF_Events_status2 DEFAULT 'Published';
    IF COL_LENGTH('Events', 'TotalSeats') IS NULL ALTER TABLE Events ADD TotalSeats INT NOT NULL CONSTRAINT DF_Events_seats2 DEFAULT 0;
    IF COL_LENGTH('Events', 'SeatsPerRow') IS NULL ALTER TABLE Events ADD SeatsPerRow INT NOT NULL CONSTRAINT DF_Events_seatsrow2 DEFAULT 10;
    IF COL_LENGTH('Events', 'MaxSeatsPerBooking') IS NULL ALTER TABLE Events ADD MaxSeatsPerBooking INT NOT NULL CONSTRAINT DF_Events_maxseats2 DEFAULT 6;
    IF COL_LENGTH('Events', 'ReservationHoldMinutes') IS NULL ALTER TABLE Events ADD ReservationHoldMinutes INT NOT NULL CONSTRAINT DF_Events_hold2 DEFAULT 15;
    IF COL_LENGTH('Events', 'WaitlistEnabled') IS NULL ALTER TABLE Events ADD WaitlistEnabled BIT NOT NULL CONSTRAINT DF_Events_waitlist2 DEFAULT 1;
    IF COL_LENGTH('Events', 'CancellationDeadlineHours') IS NULL ALTER TABLE Events ADD CancellationDeadlineHours INT NOT NULL CONSTRAINT DF_Events_canceldeadline2 DEFAULT 2;
    IF COL_LENGTH('Events', 'RefundPolicyId') IS NULL ALTER TABLE Events ADD RefundPolicyId INT NULL;
    IF COL_LENGTH('Events', 'PostponedFromDate') IS NULL ALTER TABLE Events ADD PostponedFromDate DATETIME2(0) NULL;
    IF COL_LENGTH('Events', 'CancellationReason') IS NULL ALTER TABLE Events ADD CancellationReason NVARCHAR(600) NULL;
    IF COL_LENGTH('Events', 'IsDeleted') IS NULL ALTER TABLE Events ADD IsDeleted BIT NOT NULL CONSTRAINT DF_Events_deleted2 DEFAULT 0;
    IF COL_LENGTH('Events', 'PublishedAt') IS NULL ALTER TABLE Events ADD PublishedAt DATETIME2(0) NULL;
    IF COL_LENGTH('Events', 'CreatedAt') IS NULL ALTER TABLE Events ADD CreatedAt DATETIME2(0) NOT NULL CONSTRAINT DF_Events_created2 DEFAULT GETDATE();
    IF COL_LENGTH('Events', 'UpdatedAt') IS NULL ALTER TABLE Events ADD UpdatedAt DATETIME2(0) NULL;
END

/* ------------------------------- seats ---------------------------------- */
IF OBJECT_ID('Seats', 'U') IS NULL
BEGIN
    CREATE TABLE Seats
    (
        SeatId         BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Seats PRIMARY KEY,
        EventId        INT              NOT NULL,
        Section        NVARCHAR(40)     NOT NULL,
        RowLabel       NVARCHAR(8)      NOT NULL,
        RowIndex       INT              NOT NULL,
        SeatNumber     INT              NOT NULL,
        SeatIndex      INT              NOT NULL,
        PriceMultiplier DECIMAL(5,2)    NOT NULL CONSTRAINT DF_Seats_multiplier DEFAULT 1,
        Status         NVARCHAR(16)     NOT NULL CONSTRAINT DF_Seats_status DEFAULT 'Available',
        HeldUntil      DATETIME2(0)     NULL,
        BookingId      INT              NULL,
        UpdatedAt      DATETIME2(0)     NOT NULL CONSTRAINT DF_Seats_updated DEFAULT GETDATE(),
        CONSTRAINT FK_Seats_Event FOREIGN KEY (EventId) REFERENCES Events (EventId)
    );
    CREATE UNIQUE INDEX UX_Seats_Event_Seat ON Seats (EventId, RowLabel, SeatNumber);
    CREATE INDEX IX_Seats_Event_Status ON Seats (EventId, Status);
END

/* ----------------------------- bookings --------------------------------- */
IF OBJECT_ID('EventBooking', 'U') IS NULL
BEGIN
    CREATE TABLE EventBooking
    (
        Id                INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_EventBooking PRIMARY KEY,
        BookingCode       NVARCHAR(24)      NOT NULL,
        EventId           INT               NOT NULL,
        UserId            INT               NOT NULL,
        NumberOfSeats     INT               NOT NULL,
        PricePerSeat      DECIMAL(18,2)     NOT NULL,
        BaseAmount        DECIMAL(18,2)     NOT NULL CONSTRAINT DF_EventBooking_base DEFAULT 0,
        ServiceFee        DECIMAL(18,2)     NOT NULL CONSTRAINT DF_EventBooking_fee DEFAULT 0,
        Tax               DECIMAL(18,2)     NOT NULL CONSTRAINT DF_EventBooking_tax DEFAULT 0,
        TotalAmount       DECIMAL(18,2)     NOT NULL,
        AmountPaid        DECIMAL(18,2)     NOT NULL CONSTRAINT DF_EventBooking_paid DEFAULT 0,
        AmountDue         DECIMAL(18,2)     NOT NULL CONSTRAINT DF_EventBooking_due DEFAULT 0,
        Status            NVARCHAR(24)      NOT NULL CONSTRAINT DF_EventBooking_status DEFAULT 'PendingPayment',
        BookingDate       DATETIME2(0)      NOT NULL CONSTRAINT DF_EventBooking_booked DEFAULT GETDATE(),
        EventDate         DATETIME2(0)      NOT NULL,
        PaymentMethod     NVARCHAR(30)      NULL,
        PaymentAmount     DECIMAL(18,2)     NOT NULL CONSTRAINT DF_EventBooking_payment DEFAULT 0,
        PaymentNumber     NVARCHAR(40)      NULL,
        PaymentStatus     NVARCHAR(20)      NOT NULL CONSTRAINT DF_EventBooking_paystatus DEFAULT 'Unpaid',
        EventName         NVARCHAR(200)     NULL,
        SeatList          NVARCHAR(300)     NULL,
        TicketCode        NVARCHAR(160)     NULL,
        Channel           NVARCHAR(20)      NOT NULL CONSTRAINT DF_EventBooking_channel DEFAULT 'Online',
        HoldExpiresAt     DATETIME2(0)      NULL,
        ConfirmedAt       DATETIME2(0)      NULL,
        CancelledAt       DATETIME2(0)      NULL,
        CancellationReason NVARCHAR(400)    NULL,
        CheckedInAt       DATETIME2(0)      NULL,
        CheckedInGate     NVARCHAR(40)      NULL,
        CreatedByUserId   INT               NULL,
        Notes             NVARCHAR(500)     NULL,
        CreatedAt         DATETIME2(0)      NOT NULL CONSTRAINT DF_EventBooking_created DEFAULT GETDATE()
    );
    CREATE UNIQUE INDEX UX_EventBooking_Code ON EventBooking (BookingCode);
    CREATE INDEX IX_EventBooking_User ON EventBooking (UserId, Status);
    CREATE INDEX IX_EventBooking_Event ON EventBooking (EventId, Status);
    CREATE INDEX IX_EventBooking_Hold ON EventBooking (Status, HoldExpiresAt);
END
ELSE
BEGIN
    IF COL_LENGTH('EventBooking', 'BookingCode') IS NULL ALTER TABLE EventBooking ADD BookingCode NVARCHAR(24) NULL;
    IF COL_LENGTH('EventBooking', 'BaseAmount') IS NULL ALTER TABLE EventBooking ADD BaseAmount DECIMAL(18,2) NOT NULL CONSTRAINT DF_EB_base2 DEFAULT 0;
    IF COL_LENGTH('EventBooking', 'ServiceFee') IS NULL ALTER TABLE EventBooking ADD ServiceFee DECIMAL(18,2) NOT NULL CONSTRAINT DF_EB_fee2 DEFAULT 0;
    IF COL_LENGTH('EventBooking', 'Tax') IS NULL ALTER TABLE EventBooking ADD Tax DECIMAL(18,2) NOT NULL CONSTRAINT DF_EB_tax2 DEFAULT 0;
    IF COL_LENGTH('EventBooking', 'AmountPaid') IS NULL ALTER TABLE EventBooking ADD AmountPaid DECIMAL(18,2) NOT NULL CONSTRAINT DF_EB_paid2 DEFAULT 0;
    IF COL_LENGTH('EventBooking', 'AmountDue') IS NULL ALTER TABLE EventBooking ADD AmountDue DECIMAL(18,2) NOT NULL CONSTRAINT DF_EB_due2 DEFAULT 0;
    IF COL_LENGTH('EventBooking', 'Status') IS NULL ALTER TABLE EventBooking ADD Status NVARCHAR(24) NOT NULL CONSTRAINT DF_EB_status2 DEFAULT 'Confirmed';
    IF COL_LENGTH('EventBooking', 'PaymentStatus') IS NULL ALTER TABLE EventBooking ADD PaymentStatus NVARCHAR(20) NOT NULL CONSTRAINT DF_EB_paystatus2 DEFAULT 'Unpaid';
    IF COL_LENGTH('EventBooking', 'SeatList') IS NULL ALTER TABLE EventBooking ADD SeatList NVARCHAR(300) NULL;
    IF COL_LENGTH('EventBooking', 'TicketCode') IS NULL ALTER TABLE EventBooking ADD TicketCode NVARCHAR(160) NULL;
    IF COL_LENGTH('EventBooking', 'Channel') IS NULL ALTER TABLE EventBooking ADD Channel NVARCHAR(20) NOT NULL CONSTRAINT DF_EB_channel2 DEFAULT 'Online';
    IF COL_LENGTH('EventBooking', 'HoldExpiresAt') IS NULL ALTER TABLE EventBooking ADD HoldExpiresAt DATETIME2(0) NULL;
    IF COL_LENGTH('EventBooking', 'ConfirmedAt') IS NULL ALTER TABLE EventBooking ADD ConfirmedAt DATETIME2(0) NULL;
    IF COL_LENGTH('EventBooking', 'CancelledAt') IS NULL ALTER TABLE EventBooking ADD CancelledAt DATETIME2(0) NULL;
    IF COL_LENGTH('EventBooking', 'CancellationReason') IS NULL ALTER TABLE EventBooking ADD CancellationReason NVARCHAR(400) NULL;
    IF COL_LENGTH('EventBooking', 'CheckedInAt') IS NULL ALTER TABLE EventBooking ADD CheckedInAt DATETIME2(0) NULL;
    IF COL_LENGTH('EventBooking', 'CheckedInGate') IS NULL ALTER TABLE EventBooking ADD CheckedInGate NVARCHAR(40) NULL;
    IF COL_LENGTH('EventBooking', 'CreatedByUserId') IS NULL ALTER TABLE EventBooking ADD CreatedByUserId INT NULL;
    IF COL_LENGTH('EventBooking', 'Notes') IS NULL ALTER TABLE EventBooking ADD Notes NVARCHAR(500) NULL;
    IF COL_LENGTH('EventBooking', 'CreatedAt') IS NULL ALTER TABLE EventBooking ADD CreatedAt DATETIME2(0) NOT NULL CONSTRAINT DF_EB_created2 DEFAULT GETDATE();
END

IF OBJECT_ID('BookingSeats', 'U') IS NULL
BEGIN
    CREATE TABLE BookingSeats
    (
        BookingId INT    NOT NULL,
        SeatId    BIGINT NOT NULL,
        CONSTRAINT PK_BookingSeats PRIMARY KEY (BookingId, SeatId)
    );
    CREATE INDEX IX_BookingSeats_Seat ON BookingSeats (SeatId);
END

/* ------------------------------ waitlist -------------------------------- */
IF OBJECT_ID('WaitlistEntries', 'U') IS NULL
BEGIN
    CREATE TABLE WaitlistEntries
    (
        Id                INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_WaitlistEntries PRIMARY KEY,
        EventId           INT               NOT NULL,
        UserId            INT               NOT NULL,
        SeatsRequested    INT               NOT NULL CONSTRAINT DF_Waitlist_seats DEFAULT 1,
        SectionPreference NVARCHAR(40)      NULL,
        PriorityScore     DECIMAL(18,4)     NOT NULL CONSTRAINT DF_Waitlist_priority DEFAULT 0,
        Status            NVARCHAR(20)      NOT NULL CONSTRAINT DF_Waitlist_status DEFAULT 'Waiting',
        JoinedAt          DATETIME2(0)      NOT NULL CONSTRAINT DF_Waitlist_joined DEFAULT GETDATE(),
        NotifiedAt        DATETIME2(0)      NULL,
        ClaimExpiresAt    DATETIME2(0)      NULL,
        OfferedBookingId  INT               NULL,
        Notes             NVARCHAR(300)     NULL,
        CONSTRAINT FK_Waitlist_Event FOREIGN KEY (EventId) REFERENCES Events (EventId)
    );
    CREATE INDEX IX_Waitlist_Event_Status ON WaitlistEntries (EventId, Status, PriorityScore DESC);
END

/* ------------------------- cancellation / refunds ----------------------- */
IF OBJECT_ID('CancellationRequests', 'U') IS NULL
BEGIN
    CREATE TABLE CancellationRequests
    (
        Id                INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_CancellationRequests PRIMARY KEY,
        BookingId         INT               NOT NULL,
        EventId           INT               NOT NULL,
        UserId            INT               NOT NULL,
        Reason            NVARCHAR(400)     NULL,
        Status            NVARCHAR(20)      NOT NULL CONSTRAINT DF_CancelReq_status DEFAULT 'Pending',
        RequestedAt       DATETIME2(0)      NOT NULL CONSTRAINT DF_CancelReq_requested DEFAULT GETDATE(),
        PolicyId          INT               NULL,
        MatchedTierHours  INT               NULL,
        RefundPercent     INT               NOT NULL CONSTRAINT DF_CancelReq_percent DEFAULT 0,
        RefundAmount      DECIMAL(18,2)     NOT NULL CONSTRAINT DF_CancelReq_amount DEFAULT 0,
        CancellationFee   DECIMAL(18,2)     NOT NULL CONSTRAINT DF_CancelReq_fee DEFAULT 0,
        RefundId          INT               NULL,
        ReviewedBy        INT               NULL,
        ReviewedAt        DATETIME2(0)      NULL,
        ReviewNotes       NVARCHAR(400)     NULL
    );
    CREATE INDEX IX_CancelReq_Event_Status ON CancellationRequests (EventId, Status);
END

IF OBJECT_ID('Refunds', 'U') IS NULL
BEGIN
    CREATE TABLE Refunds
    (
        RefundId         INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Refunds PRIMARY KEY,
        BookingId        INT               NOT NULL,
        EventId          INT               NOT NULL,
        UserId           INT               NOT NULL,
        AmountPaid       DECIMAL(18,2)     NOT NULL,
        RefundPercent    INT               NOT NULL,
        RefundAmount     DECIMAL(18,2)     NOT NULL,
        CancellationFee  DECIMAL(18,2)     NOT NULL CONSTRAINT DF_Refunds_fee DEFAULT 0,
        Status           NVARCHAR(20)      NOT NULL CONSTRAINT DF_Refunds_status DEFAULT 'Pending',
        Reason           NVARCHAR(400)     NULL,
        PolicyId         INT               NULL,
        RequestedAt      DATETIME2(0)      NOT NULL CONSTRAINT DF_Refunds_requested DEFAULT GETDATE(),
        ReviewedBy       INT               NULL,
        ReviewedAt       DATETIME2(0)      NULL,
        ProcessedAt      DATETIME2(0)      NULL,
        TransactionRef   NVARCHAR(80)      NULL,
        Notes            NVARCHAR(400)     NULL
    );
    CREATE INDEX IX_Refunds_Event_Status ON Refunds (EventId, Status);
END

/* --------------------------- communication ------------------------------ */
IF OBJECT_ID('Notifications', 'U') IS NULL
BEGIN
    CREATE TABLE Notifications
    (
        Id           BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Notifications PRIMARY KEY,
        UserId       INT            NULL,
        EventId      INT            NULL,
        BookingId    INT            NULL,
        Channel      NVARCHAR(16)   NOT NULL CONSTRAINT DF_Notifications_channel DEFAULT 'InApp',
        Recipient    NVARCHAR(255)  NULL,
        Subject      NVARCHAR(200)  NULL,
        Body         NVARCHAR(MAX)  NULL,
        Status       NVARCHAR(16)   NOT NULL CONSTRAINT DF_Notifications_status DEFAULT 'Queued',
        Provider     NVARCHAR(30)   NULL,
        ProviderMessageId NVARCHAR(120) NULL,
        Error        NVARCHAR(500)  NULL,
        CreatedAt    DATETIME2(0)   NOT NULL CONSTRAINT DF_Notifications_created DEFAULT GETDATE(),
        SentAt       DATETIME2(0)   NULL
    );
    CREATE INDEX IX_Notifications_User ON Notifications (UserId, CreatedAt DESC);
    CREATE INDEX IX_Notifications_Event ON Notifications (EventId);
END

IF OBJECT_ID('Announcements', 'U') IS NULL
BEGIN
    CREATE TABLE Announcements
    (
        Id             INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Announcements PRIMARY KEY,
        EventId        INT            NOT NULL,
        OrganizerId    INT            NOT NULL,
        Title          NVARCHAR(200)  NOT NULL,
        Body           NVARCHAR(MAX)  NOT NULL,
        Audience       NVARCHAR(30)   NOT NULL CONSTRAINT DF_Announcements_audience DEFAULT 'All',
        Channels       NVARCHAR(60)   NOT NULL CONSTRAINT DF_Announcements_channels DEFAULT 'Email,SMS',
        RecipientCount INT            NOT NULL CONSTRAINT DF_Announcements_count DEFAULT 0,
        CreatedAt      DATETIME2(0)   NOT NULL CONSTRAINT DF_Announcements_created DEFAULT GETDATE()
    );
END

IF OBJECT_ID('SupportTickets', 'U') IS NULL
BEGIN
    CREATE TABLE SupportTickets
    (
        Id          INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_SupportTickets PRIMARY KEY,
        UserId      INT            NOT NULL,
        EventId     INT            NULL,
        Subject     NVARCHAR(200)  NOT NULL,
        Message     NVARCHAR(MAX)  NOT NULL,
        Status      NVARCHAR(20)   NOT NULL CONSTRAINT DF_Support_status DEFAULT 'Open',
        Answer      NVARCHAR(MAX)  NULL,
        AnsweredBy  INT            NULL,
        CreatedAt   DATETIME2(0)   NOT NULL CONSTRAINT DF_Support_created DEFAULT GETDATE(),
        AnsweredAt  DATETIME2(0)   NULL
    );
END

/* ---------------------------- event day --------------------------------- */
IF OBJECT_ID('ScanLogs', 'U') IS NULL
BEGIN
    CREATE TABLE ScanLogs
    (
        Id          BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_ScanLogs PRIMARY KEY,
        BookingId   INT            NULL,
        EventId     INT            NULL,
        TicketCode  NVARCHAR(160)  NULL,
        Result      NVARCHAR(20)   NOT NULL,
        Message     NVARCHAR(300)  NULL,
        Gate        NVARCHAR(40)   NULL,
        ScannedBy   INT            NULL,
        ScannedAt   DATETIME2(0)   NOT NULL CONSTRAINT DF_ScanLogs_time DEFAULT GETDATE()
    );
    CREATE INDEX IX_ScanLogs_Event ON ScanLogs (EventId, ScannedAt DESC);
END

/* ------------------------------- payments -------------------------------- */
IF OBJECT_ID('PaymentHistory', 'U') IS NULL
BEGIN
    CREATE TABLE PaymentHistory
    (
        Id            INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_PaymentHistory PRIMARY KEY,
        UserId        INT            NOT NULL,
        BookingId     INT            NOT NULL,
        PaymentAmount DECIMAL(18,2)  NOT NULL,
        PaymentDate   DATETIME2(0)   NOT NULL CONSTRAINT DF_PaymentHistory_date DEFAULT GETDATE(),
        PaymentMethod NVARCHAR(30)   NULL,
        PaymentNumber NVARCHAR(40)   NULL,
        TransactionRef NVARCHAR(80)  NULL,
        PaymentType   NVARCHAR(16)   NOT NULL CONSTRAINT DF_PaymentHistory_type DEFAULT 'Payment',
        Status        NVARCHAR(16)   NOT NULL CONSTRAINT DF_PaymentHistory_status DEFAULT 'Completed'
    );
    CREATE INDEX IX_PaymentHistory_Booking ON PaymentHistory (BookingId);
END

/* ------------------------------- audit ----------------------------------- */
IF OBJECT_ID('AuditLog', 'U') IS NULL
BEGIN
    CREATE TABLE AuditLog
    (
        Id        BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_AuditLog PRIMARY KEY,
        UserId    INT            NULL,
        Action    NVARCHAR(60)   NOT NULL,
        Entity    NVARCHAR(40)   NULL,
        EntityId  NVARCHAR(40)   NULL,
        Details   NVARCHAR(MAX)  NULL,
        CreatedAt DATETIME2(0)   NOT NULL CONSTRAINT DF_AuditLog_created DEFAULT GETDATE()
    );
END

IF OBJECT_ID('AppSettings', 'U') IS NULL
BEGIN
    CREATE TABLE AppSettings
    (
        SettingKey   NVARCHAR(80)  NOT NULL CONSTRAINT PK_AppSettings PRIMARY KEY,
        SettingValue NVARCHAR(400) NOT NULL
    );
END

/* ============================================================================
   Refund channel / gateway tracking (added for the refund-method requirement)
   ============================================================================ */

IF COL_LENGTH('Refunds', 'RefundMethod') IS NULL
    ALTER TABLE Refunds ADD RefundMethod NVARCHAR(30) NULL;
IF COL_LENGTH('Refunds', 'RefundAccount') IS NULL
    ALTER TABLE Refunds ADD RefundAccount NVARCHAR(60) NULL;
IF COL_LENGTH('Refunds', 'GatewayName') IS NULL
    ALTER TABLE Refunds ADD GatewayName NVARCHAR(40) NULL;
IF COL_LENGTH('Refunds', 'GatewayRef') IS NULL
    ALTER TABLE Refunds ADD GatewayRef NVARCHAR(80) NULL;
IF COL_LENGTH('Refunds', 'GatewayStatus') IS NULL
    ALTER TABLE Refunds ADD GatewayStatus NVARCHAR(30) NULL;
IF COL_LENGTH('Refunds', 'GatewayMessage') IS NULL
    ALTER TABLE Refunds ADD GatewayMessage NVARCHAR(400) NULL;

IF COL_LENGTH('PaymentHistory', 'GatewayName') IS NULL
    ALTER TABLE PaymentHistory ADD GatewayName NVARCHAR(40) NULL;
IF COL_LENGTH('PaymentHistory', 'GatewayPaymentId') IS NULL
    ALTER TABLE PaymentHistory ADD GatewayPaymentId NVARCHAR(80) NULL;

IF COL_LENGTH('RefundPolicies', 'RefundMethod') IS NULL
    ALTER TABLE RefundPolicies ADD RefundMethod NVARCHAR(20) NULL;

/* Per-payment gateway metadata so a refund can be sent back through the
   exact channel (and gateway payment id) the customer originally used. */
IF OBJECT_ID('PaymentGatewayTransactions', 'U') IS NULL
BEGIN
    CREATE TABLE PaymentGatewayTransactions
    (
        Id           BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_PaymentGatewayTransactions PRIMARY KEY,
        BookingId    INT           NOT NULL,
        UserId       INT           NOT NULL,
        Direction    NVARCHAR(10)  NOT NULL, -- Payment | Refund
        GatewayName  NVARCHAR(40)  NOT NULL,
        GatewayPaymentId NVARCHAR(80) NULL,   -- bKash paymentID
        GatewayTrxId NVARCHAR(80)  NULL,      -- bKash trxID
        GatewayRefundId  NVARCHAR(80) NULL,   -- bKash refundTrxID
        Amount       DECIMAL(18,2) NOT NULL,
        Channel      NVARCHAR(30)  NULL,      -- bkash / nagad / card / cash
        Account      NVARCHAR(60)  NULL,      -- wallet number / masked card
        Status       NVARCHAR(20)  NOT NULL,
        Message      NVARCHAR(400) NULL,
        RawResponse  NVARCHAR(MAX) NULL,
        CreatedAt    DATETIME2(0)  NOT NULL CONSTRAINT DF_PGT_created DEFAULT GETDATE()
    );
    CREATE INDEX IX_PGT_Booking ON PaymentGatewayTransactions (BookingId, Direction);
END

/* ============================================================================
   Booking immutability guard
   ----------------------------------------------------------------------------
   Requirement: an organizer must never remove a booking.
   The API already has no delete-booking endpoint, but a database guard makes the
   rule impossible to break by accident (a stray script, a future refactor, an
   admin tool). Bookings are cancelled, refunded and archived - never deleted -
   so the money trail and attendance history always survive.
   ============================================================================ */

CREATE OR ALTER TRIGGER TR_EventBooking_BlockDelete
ON EventBooking
INSTEAD OF DELETE
AS
BEGIN
    SET NOCOUNT ON;

    DECLARE @blocked INT = (SELECT COUNT(*) FROM deleted);

    IF @blocked > 0
    BEGIN
        RAISERROR (
            'Bookings cannot be deleted. Cancel and refund the booking instead so the audit trail survives. (%d row(s) blocked)',
            16, 1, @blocked);
        RETURN;
    END
END
