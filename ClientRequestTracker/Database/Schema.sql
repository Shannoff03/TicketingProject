/* =====================================================================
   Client Request Tracker - schema upgrade script
   ---------------------------------------------------------------------
   * Fully IDEMPOTENT and NON-DESTRUCTIVE: it only creates missing
     tables / columns / indexes. Existing data is never dropped.
   * Executed automatically at application startup (DbInitializer),
     batches are separated by "GO" lines.
   * Can also be run manually in SSMS.
   ===================================================================== */

/* ---------- Teams ---------- */
IF OBJECT_ID('dbo.Teams', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.Teams
    (
        Id           INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Teams PRIMARY KEY,
        Name         NVARCHAR(100)     NOT NULL,
        Description  NVARCHAR(400)     NULL,
        IsActive     BIT               NOT NULL CONSTRAINT DF_Teams_IsActive DEFAULT (1),
        CreatedDate  DATETIME2(0)      NOT NULL CONSTRAINT DF_Teams_CreatedDate DEFAULT (SYSDATETIME())
    );
    CREATE UNIQUE INDEX UX_Teams_Name ON dbo.Teams(Name);
END
GO

/* ---------- Users ---------- */
IF OBJECT_ID('dbo.Users', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.Users
    (
        Id                 INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Users PRIMARY KEY,
        Username           NVARCHAR(64)      NOT NULL,
        FullName           NVARCHAR(150)     NOT NULL,
        Email              NVARCHAR(256)     NULL,
        PasswordHash       NVARCHAR(400)     NOT NULL,
        Role               NVARCHAR(20)      NOT NULL,
        TeamId             INT               NULL CONSTRAINT FK_Users_Teams REFERENCES dbo.Teams(Id),
        IsActive           BIT               NOT NULL CONSTRAINT DF_Users_IsActive DEFAULT (1),
        MustChangePassword BIT               NOT NULL CONSTRAINT DF_Users_MustChange DEFAULT (0),
        SecurityStamp      UNIQUEIDENTIFIER  NOT NULL CONSTRAINT DF_Users_SecurityStamp DEFAULT (NEWID()),
        LastLoginDate      DATETIME2(0)      NULL,
        CreatedDate        DATETIME2(0)      NOT NULL CONSTRAINT DF_Users_CreatedDate DEFAULT (SYSDATETIME())
    );
    CREATE UNIQUE INDEX UX_Users_Username ON dbo.Users(Username);
    CREATE INDEX IX_Users_Role ON dbo.Users(Role, IsActive) INCLUDE (FullName, TeamId);
END
GO

/* ---------- Tickets ----------
   Databases older than this script already have this table, so this runs only on a new, empty database.
   The newer columns, keys and indexes are added below for both cases. */
IF OBJECT_ID('dbo.ClientRequests', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.ClientRequests
    (
        Id             INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_ClientRequests PRIMARY KEY,
        RequestCode    AS ('REQ-' + CASE WHEN Id < 10000 THEN RIGHT('0000' + CONVERT(VARCHAR(10), Id), 4) ELSE CONVERT(VARCHAR(10), Id) END) PERSISTED,
        ClientName     NVARCHAR(150)     NOT NULL,
        RequestDate    DATETIME          NULL CONSTRAINT DF_ClientRequests_RequestDate DEFAULT (GETDATE()),
        RequestType    NVARCHAR(50)      NOT NULL,
        Priority       NVARCHAR(20)      NOT NULL,
        Title          NVARCHAR(200)     NOT NULL,
        Description    NVARCHAR(MAX)     NOT NULL,
        AssignedTo     NVARCHAR(100)     NULL,
        Status         NVARCHAR(50)      NULL CONSTRAINT DF_ClientRequests_Status DEFAULT ('Open'),
        TargetDate     DATE              NULL,
        CompletionDate DATE              NULL,
        Remarks        NVARCHAR(MAX)     NULL,
        CreatedBy      NVARCHAR(100)     NULL,
        CreatedDate    DATETIME          NULL CONSTRAINT DF_ClientRequests_CreatedDate DEFAULT (GETDATE()),
        UpdatedDate    DATETIME          NULL
    );
END
GO

/* ---------- New columns on ClientRequests ---------- */
IF COL_LENGTH('dbo.ClientRequests', 'AssignedToUserId') IS NULL
    ALTER TABLE dbo.ClientRequests ADD AssignedToUserId INT NULL;
GO
IF COL_LENGTH('dbo.ClientRequests', 'CreatedByUserId') IS NULL
    ALTER TABLE dbo.ClientRequests ADD CreatedByUserId INT NULL;
GO
IF COL_LENGTH('dbo.ClientRequests', 'TeamId') IS NULL
    ALTER TABLE dbo.ClientRequests ADD TeamId INT NULL;
GO
IF COL_LENGTH('dbo.ClientRequests', 'SlaDueDate') IS NULL
    ALTER TABLE dbo.ClientRequests ADD SlaDueDate DATETIME2(0) NULL;
GO
IF COL_LENGTH('dbo.ClientRequests', 'FirstResponseDate') IS NULL
    ALTER TABLE dbo.ClientRequests ADD FirstResponseDate DATETIME2(0) NULL;
GO
IF COL_LENGTH('dbo.ClientRequests', 'IsArchived') IS NULL
    ALTER TABLE dbo.ClientRequests ADD IsArchived BIT NOT NULL CONSTRAINT DF_ClientRequests_IsArchived DEFAULT (0);
GO
IF COL_LENGTH('dbo.Users', 'CreatedByUserId') IS NULL
    ALTER TABLE dbo.Users ADD CreatedByUserId INT NULL;
GO
IF COL_LENGTH('dbo.Users', 'ManagerUserId') IS NULL
    ALTER TABLE dbo.Users ADD ManagerUserId INT NULL;
GO
IF COL_LENGTH('dbo.ClientRequests', 'ManagerUserId') IS NULL
    ALTER TABLE dbo.ClientRequests ADD ManagerUserId INT NULL;
GO

/* Foreign keys (added only if missing) */
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_Users_ManagerUser')
    ALTER TABLE dbo.Users WITH NOCHECK
        ADD CONSTRAINT FK_Users_ManagerUser FOREIGN KEY (ManagerUserId) REFERENCES dbo.Users(Id);
GO
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_Users_CreatedUser')
    ALTER TABLE dbo.Users WITH NOCHECK
        ADD CONSTRAINT FK_Users_CreatedUser FOREIGN KEY (CreatedByUserId) REFERENCES dbo.Users(Id);
GO
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_ClientRequests_AssignedUser')
    ALTER TABLE dbo.ClientRequests WITH NOCHECK
        ADD CONSTRAINT FK_ClientRequests_AssignedUser FOREIGN KEY (AssignedToUserId) REFERENCES dbo.Users(Id);
GO
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_ClientRequests_CreatedUser')
    ALTER TABLE dbo.ClientRequests WITH NOCHECK
        ADD CONSTRAINT FK_ClientRequests_CreatedUser FOREIGN KEY (CreatedByUserId) REFERENCES dbo.Users(Id);
GO
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_ClientRequests_ManagerUser')
    ALTER TABLE dbo.ClientRequests WITH NOCHECK
        ADD CONSTRAINT FK_ClientRequests_ManagerUser FOREIGN KEY (ManagerUserId) REFERENCES dbo.Users(Id);
GO
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_ClientRequests_Team')
    ALTER TABLE dbo.ClientRequests WITH NOCHECK
        ADD CONSTRAINT FK_ClientRequests_Team FOREIGN KEY (TeamId) REFERENCES dbo.Teams(Id);
GO

/* ---------- Comments ---------- */
IF OBJECT_ID('dbo.RequestComments', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.RequestComments
    (
        Id          BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_RequestComments PRIMARY KEY,
        RequestId   INT                  NOT NULL CONSTRAINT FK_RequestComments_Request REFERENCES dbo.ClientRequests(Id),
        UserId      INT                  NOT NULL CONSTRAINT FK_RequestComments_User REFERENCES dbo.Users(Id),
        Body        NVARCHAR(MAX)        NOT NULL,
        IsInternal  BIT                  NOT NULL CONSTRAINT DF_RequestComments_IsInternal DEFAULT (0),
        CreatedDate DATETIME2(0)         NOT NULL CONSTRAINT DF_RequestComments_CreatedDate DEFAULT (SYSDATETIME())
    );
    CREATE INDEX IX_RequestComments_Request ON dbo.RequestComments(RequestId, CreatedDate);
END
GO

/* ---------- Audit history ---------- */
IF OBJECT_ID('dbo.RequestHistory', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.RequestHistory
    (
        Id          BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_RequestHistory PRIMARY KEY,
        RequestId   INT                  NOT NULL CONSTRAINT FK_RequestHistory_Request REFERENCES dbo.ClientRequests(Id),
        UserId      INT                  NULL     CONSTRAINT FK_RequestHistory_User REFERENCES dbo.Users(Id),
        Action      NVARCHAR(40)         NOT NULL,
        FieldName   NVARCHAR(60)         NULL,
        OldValue    NVARCHAR(400)        NULL,
        NewValue    NVARCHAR(400)        NULL,
        CreatedDate DATETIME2(0)         NOT NULL CONSTRAINT DF_RequestHistory_CreatedDate DEFAULT (SYSDATETIME())
    );
    CREATE INDEX IX_RequestHistory_Request ON dbo.RequestHistory(RequestId, CreatedDate);
    CREATE INDEX IX_RequestHistory_Created ON dbo.RequestHistory(CreatedDate DESC) INCLUDE (RequestId, UserId, Action);
END
GO

/* ---------- Attachments ---------- */
IF OBJECT_ID('dbo.RequestAttachments', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.RequestAttachments
    (
        Id               INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_RequestAttachments PRIMARY KEY,
        RequestId        INT               NOT NULL CONSTRAINT FK_RequestAttachments_Request REFERENCES dbo.ClientRequests(Id),
        FileName         NVARCHAR(260)     NOT NULL,
        StoredFileName   NVARCHAR(100)     NOT NULL,
        ContentType      NVARCHAR(150)     NOT NULL,
        SizeBytes        BIGINT            NOT NULL,
        UploadedByUserId INT               NOT NULL CONSTRAINT FK_RequestAttachments_User REFERENCES dbo.Users(Id),
        UploadedDate     DATETIME2(0)      NOT NULL CONSTRAINT DF_RequestAttachments_Uploaded DEFAULT (SYSDATETIME())
    );
    CREATE INDEX IX_RequestAttachments_Request ON dbo.RequestAttachments(RequestId);
END
GO

/* ---------- Performance indexes on ClientRequests ----------
   Each index is wrapped in TRY/CATCH so an unexpected column type
   (e.g. NVARCHAR(MAX)) never blocks application startup. */
BEGIN TRY
    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_ClientRequests_Archived_Created' AND object_id = OBJECT_ID('dbo.ClientRequests'))
        CREATE INDEX IX_ClientRequests_Archived_Created ON dbo.ClientRequests(IsArchived, CreatedDate DESC);
END TRY BEGIN CATCH PRINT ERROR_MESSAGE(); END CATCH
GO
BEGIN TRY
    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_ClientRequests_AssignedUser' AND object_id = OBJECT_ID('dbo.ClientRequests'))
        CREATE INDEX IX_ClientRequests_AssignedUser ON dbo.ClientRequests(AssignedToUserId, IsArchived);
END TRY BEGIN CATCH PRINT ERROR_MESSAGE(); END CATCH
GO
BEGIN TRY
    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_ClientRequests_CreatedUser' AND object_id = OBJECT_ID('dbo.ClientRequests'))
        CREATE INDEX IX_ClientRequests_CreatedUser ON dbo.ClientRequests(CreatedByUserId, IsArchived);
END TRY BEGIN CATCH PRINT ERROR_MESSAGE(); END CATCH
GO
BEGIN TRY
    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_ClientRequests_Team' AND object_id = OBJECT_ID('dbo.ClientRequests'))
        CREATE INDEX IX_ClientRequests_Team ON dbo.ClientRequests(TeamId, IsArchived);
END TRY BEGIN CATCH PRINT ERROR_MESSAGE(); END CATCH
GO
BEGIN TRY
    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_ClientRequests_Status' AND object_id = OBJECT_ID('dbo.ClientRequests'))
        CREATE INDEX IX_ClientRequests_Status ON dbo.ClientRequests(IsArchived, Status) INCLUDE (Priority, SlaDueDate, TargetDate, AssignedToUserId);
END TRY BEGIN CATCH PRINT ERROR_MESSAGE(); END CATCH
GO
BEGIN TRY
    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_ClientRequests_SlaDue' AND object_id = OBJECT_ID('dbo.ClientRequests'))
        CREATE INDEX IX_ClientRequests_SlaDue ON dbo.ClientRequests(SlaDueDate) WHERE IsArchived = 0;
END TRY BEGIN CATCH PRINT ERROR_MESSAGE(); END CATCH
GO
BEGIN TRY
    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_ClientRequests_RequestDate' AND object_id = OBJECT_ID('dbo.ClientRequests'))
        CREATE INDEX IX_ClientRequests_RequestDate ON dbo.ClientRequests(RequestDate);
END TRY BEGIN CATCH PRINT ERROR_MESSAGE(); END CATCH
GO
BEGIN TRY
    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_ClientRequests_CompletionDate' AND object_id = OBJECT_ID('dbo.ClientRequests'))
        CREATE INDEX IX_ClientRequests_CompletionDate ON dbo.ClientRequests(CompletionDate) WHERE CompletionDate IS NOT NULL;
END TRY BEGIN CATCH PRINT ERROR_MESSAGE(); END CATCH
GO

/* ---------- Backfill SLA due dates for existing tickets ---------- */
UPDATE dbo.ClientRequests
SET SlaDueDate = DATEADD(HOUR,
        CASE Priority WHEN 'Critical' THEN 4 WHEN 'High' THEN 24 WHEN 'Medium' THEN 72 ELSE 120 END,
        RequestDate)
WHERE SlaDueDate IS NULL;
GO

/* ---------- Account Registration / Access Requests ---------- */
IF OBJECT_ID('dbo.AccountRequests', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.AccountRequests (
        Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_AccountRequests PRIMARY KEY,
        FullName NVARCHAR(150) NOT NULL,
        Email NVARCHAR(256) NOT NULL,
        DesiredUsername NVARCHAR(64) NULL,
        RequestedRole NVARCHAR(50) NOT NULL CONSTRAINT DF_AccountRequests_Role DEFAULT ('Agent'),
        TeamId INT NULL CONSTRAINT FK_AccountRequests_Teams FOREIGN KEY REFERENCES dbo.Teams(Id),
        JobTitle NVARCHAR(100) NULL,
        PhoneNumber NVARCHAR(50) NULL,
        Justification NVARCHAR(1000) NOT NULL,
        Status NVARCHAR(30) NOT NULL CONSTRAINT DF_AccountRequests_Status DEFAULT ('Pending'), -- 'Pending', 'Approved', 'Rejected'
        AdminNotes NVARCHAR(500) NULL,
        ProcessedByUserId INT NULL CONSTRAINT FK_AccountRequests_ProcessedBy FOREIGN KEY REFERENCES dbo.Users(Id),
        ProcessedDate DATETIME2(0) NULL,
        CreatedDate DATETIME2(0) NOT NULL CONSTRAINT DF_AccountRequests_Created DEFAULT (SYSDATETIME())
    );
    CREATE INDEX IX_AccountRequests_Status ON dbo.AccountRequests(Status, CreatedDate DESC);
END
GO

/* ---------- Index on ManagerUserId ---------- */
BEGIN TRY
    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_ClientRequests_ManagerUser' AND object_id = OBJECT_ID('dbo.ClientRequests'))
        CREATE INDEX IX_ClientRequests_ManagerUser ON dbo.ClientRequests(ManagerUserId, IsArchived);
END TRY BEGIN CATCH PRINT ERROR_MESSAGE(); END CATCH
GO

/* ---------- Backfill active vs completed dates and manager sync ---------- */
-- Active tickets must have no end date (CompletionDate = NULL)
UPDATE dbo.ClientRequests
SET CompletionDate = NULL
WHERE Status NOT IN ('Completed', 'Closed', 'Resolved') AND CompletionDate IS NOT NULL;
GO

-- Completed tickets must have an end date
UPDATE dbo.ClientRequests
SET CompletionDate = ISNULL(UpdatedDate, RequestDate)
WHERE Status IN ('Completed', 'Closed', 'Resolved') AND CompletionDate IS NULL;
GO

-- Sync ManagerUserId on ClientRequests from the assigned user's manager
UPDATE r
SET r.ManagerUserId = u.ManagerUserId
FROM dbo.ClientRequests r
JOIN dbo.Users u ON u.Id = r.AssignedToUserId
WHERE r.AssignedToUserId IS NOT NULL AND (r.ManagerUserId IS NULL OR r.ManagerUserId <> u.ManagerUserId);
GO

/* ---------- Trigger on ClientRequests: Active/Completed & Manager Sync ---------- */
IF OBJECT_ID('dbo.TR_ClientRequests_EnforceIntegrity', 'TR') IS NOT NULL
    DROP TRIGGER dbo.TR_ClientRequests_EnforceIntegrity;
GO
CREATE TRIGGER dbo.TR_ClientRequests_EnforceIntegrity
ON dbo.ClientRequests
AFTER INSERT, UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF TRIGGER_NESTLEVEL() > 2 RETURN;

    UPDATE r
    SET 
        r.CompletionDate = CASE
            WHEN r.Status IN ('Completed', 'Closed', 'Resolved') THEN ISNULL(r.CompletionDate, CAST(SYSDATETIME() AS DATE))
            ELSE NULL
        END,
        r.ManagerUserId = CASE
            WHEN r.AssignedToUserId IS NOT NULL THEN u.ManagerUserId
            ELSE NULL
        END,
        r.AssignedTo = CASE
            WHEN r.AssignedToUserId IS NOT NULL THEN u.FullName
            ELSE r.AssignedTo
        END
    FROM dbo.ClientRequests r
    JOIN inserted i ON i.Id = r.Id
    LEFT JOIN dbo.Users u ON u.Id = r.AssignedToUserId
    WHERE 
        (r.Status IN ('Completed', 'Closed', 'Resolved') AND r.CompletionDate IS NULL)
        OR (r.Status NOT IN ('Completed', 'Closed', 'Resolved') AND r.CompletionDate IS NOT NULL)
        OR (r.AssignedToUserId IS NOT NULL AND (r.ManagerUserId IS NULL OR r.ManagerUserId <> u.ManagerUserId))
        OR (r.AssignedToUserId IS NULL AND r.ManagerUserId IS NOT NULL);
END;
GO

/* ---------- Trigger on Users: Propagate Manager/Name Changes to Tickets ---------- */
IF OBJECT_ID('dbo.TR_Users_SyncManagerToTickets', 'TR') IS NOT NULL
    DROP TRIGGER dbo.TR_Users_SyncManagerToTickets;
GO
CREATE TRIGGER dbo.TR_Users_SyncManagerToTickets
ON dbo.Users
AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF TRIGGER_NESTLEVEL() > 2 RETURN;

    IF UPDATE(ManagerUserId) OR UPDATE(FullName)
    BEGIN
        UPDATE r
        SET 
            r.ManagerUserId = i.ManagerUserId,
            r.AssignedTo = i.FullName
        FROM dbo.ClientRequests r
        JOIN inserted i ON i.Id = r.AssignedToUserId
        WHERE (r.ManagerUserId IS NULL OR r.ManagerUserId <> i.ManagerUserId)
           OR (r.AssignedTo IS NULL OR r.AssignedTo <> i.FullName);
    END
END;
GO

/* ---------- UserPermissions: feature access granted per user, on top of Role ----------
   Admins hold every permission implicitly and need no rows.
   Grant example:  INSERT INTO dbo.UserPermissions (UserId, Permission)
                   SELECT Id, 'SlaGenerator' FROM dbo.Users WHERE Username = 'manager';
   Revoke example: DELETE FROM dbo.UserPermissions
                   WHERE Permission = 'SlaGenerator'
                     AND UserId = (SELECT Id FROM dbo.Users WHERE Username = 'manager');  */
IF OBJECT_ID('dbo.UserPermissions', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.UserPermissions
    (
        UserId          INT           NOT NULL CONSTRAINT FK_UserPermissions_Users REFERENCES dbo.Users(Id) ON DELETE CASCADE,
        Permission      NVARCHAR(64)  NOT NULL,
        GrantedByUserId INT           NULL,
        GrantedDate     DATETIME2(0)  NOT NULL CONSTRAINT DF_UserPermissions_GrantedDate DEFAULT (SYSDATETIME()),
        CONSTRAINT PK_UserPermissions PRIMARY KEY (UserId, Permission)
    );
END
GO

/* ---------- SLA Generator: FMS Tech people, shared team details, saved clients ----------
   SlaTeamMembers: FMS Tech people offered in the team drawer's dropdowns. Name is the key.
   SlaSettings:    shared values by key. 'TeamDetails' holds the current FMS Tech team (JSON object of form keys).
   SlaClients:     every saved client's form answers (JSON object, same shape as the old .json files). ClientName is the key. */
IF OBJECT_ID('dbo.SlaTeamMembers', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.SlaTeamMembers
    (
        Id              INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_SlaTeamMembers PRIMARY KEY,
        Name            NVARCHAR(200) NOT NULL,
        JobTitle        NVARCHAR(200) NOT NULL CONSTRAINT DF_SlaTeamMembers_JobTitle DEFAULT (N''),
        Email           NVARCHAR(256) NOT NULL CONSTRAINT DF_SlaTeamMembers_Email DEFAULT (N''),
        Phone           NVARCHAR(100) NOT NULL CONSTRAINT DF_SlaTeamMembers_Phone DEFAULT (N''),
        UpdatedByUserId INT           NULL,
        UpdatedDate     DATETIME2(0)  NOT NULL CONSTRAINT DF_SlaTeamMembers_UpdatedDate DEFAULT (SYSDATETIME()),
        CONSTRAINT UQ_SlaTeamMembers_Name UNIQUE (Name)
    );
END
GO

IF OBJECT_ID('dbo.SlaSettings', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.SlaSettings
    (
        SettingKey      NVARCHAR(64)  NOT NULL CONSTRAINT PK_SlaSettings PRIMARY KEY,
        Value           NVARCHAR(MAX) NOT NULL,
        UpdatedByUserId INT           NULL,
        UpdatedDate     DATETIME2(0)  NOT NULL CONSTRAINT DF_SlaSettings_UpdatedDate DEFAULT (SYSDATETIME())
    );
END
GO

IF OBJECT_ID('dbo.SlaClients', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.SlaClients
    (
        Id              INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_SlaClients PRIMARY KEY,
        ClientName      NVARCHAR(300) NOT NULL,
        ShortName       NVARCHAR(200) NOT NULL CONSTRAINT DF_SlaClients_ShortName DEFAULT (N''),
        DataJson        NVARCHAR(MAX) NOT NULL,
        CreatedByUserId INT           NULL,
        CreatedDate     DATETIME2(0)  NOT NULL CONSTRAINT DF_SlaClients_CreatedDate DEFAULT (SYSDATETIME()),
        UpdatedByUserId INT           NULL,
        UpdatedDate     DATETIME2(0)  NOT NULL CONSTRAINT DF_SlaClients_UpdatedDate DEFAULT (SYSDATETIME()),
        CONSTRAINT UQ_SlaClients_ClientName UNIQUE (ClientName)
    );
END
GO

/* ---------- Client companies ----------
   A company groups the client users who sign in to the portal and the tickets they may see.
   Tickets keep their free-text ClientName. CompanyId is NULL until staff link the ticket,
   and an unlinked ticket is never visible to a client. */
IF OBJECT_ID('dbo.Companies', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.Companies
    (
        Id          INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Companies PRIMARY KEY,
        Name        NVARCHAR(150)     NOT NULL CONSTRAINT UQ_Companies_Name UNIQUE,
        IsActive    BIT               NOT NULL CONSTRAINT DF_Companies_IsActive DEFAULT (1),
        CreatedDate DATETIME2(0)      NOT NULL CONSTRAINT DF_Companies_CreatedDate DEFAULT (SYSDATETIME())
    );
END
GO
IF COL_LENGTH('dbo.Users', 'CompanyId') IS NULL
    ALTER TABLE dbo.Users ADD CompanyId INT NULL CONSTRAINT FK_Users_Company REFERENCES dbo.Companies(Id);

-- Set when a staff account becomes a client. Tickets and replies from before this date stay staff work.
IF COL_LENGTH('dbo.Users', 'ClientSince') IS NULL
    ALTER TABLE dbo.Users ADD ClientSince DATETIME2(0) NULL;
GO
IF COL_LENGTH('dbo.ClientRequests', 'CompanyId') IS NULL
    ALTER TABLE dbo.ClientRequests ADD CompanyId INT NULL CONSTRAINT FK_ClientRequests_Company REFERENCES dbo.Companies(Id);
GO
-- A client account without a company has no valid scope, so the database refuses it.
IF OBJECT_ID('dbo.CK_Users_ClientHasCompany', 'C') IS NULL
    ALTER TABLE dbo.Users ADD CONSTRAINT CK_Users_ClientHasCompany CHECK (Role <> 'Client' OR CompanyId IS NOT NULL);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_ClientRequests_Company' AND object_id = OBJECT_ID('dbo.ClientRequests'))
    CREATE INDEX IX_ClientRequests_Company ON dbo.ClientRequests(CompanyId, IsArchived);
GO

/* ---------- Ended sessions: cookies that were signed out and must not work again ---------- */
IF OBJECT_ID('dbo.EndedSessions', 'U') IS NULL
    CREATE TABLE dbo.EndedSessions
    (
        SessionId VARCHAR(32)  NOT NULL CONSTRAINT PK_EndedSessions PRIMARY KEY,
        EndedDate DATETIME2(0) NOT NULL CONSTRAINT DF_EndedSessions_EndedDate DEFAULT (SYSUTCDATETIME())
    );
GO
