-- DB Compare sample "Target" database: source.sql with deliberate differences, each marked below.


-- Filtered indexes and computed columns need these; sqlcmd turns QUOTED_IDENTIFIER off unless run with -I.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
CREATE TABLE dbo.Roles
(
    Id   int          NOT NULL CONSTRAINT PK_Roles PRIMARY KEY,
    Name nvarchar(50) NOT NULL CONSTRAINT UQ_Roles_Name UNIQUE
);
GO
CREATE TABLE dbo.Users
(
    Id          int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Users PRIMARY KEY,
    Name        nvarchar(50) NOT NULL,                       -- MODIFIED: length 100 -> 50
    Email       nvarchar(200) NULL,
    RoleId      int NOT NULL CONSTRAINT FK_Users_Roles REFERENCES dbo.Roles (Id),  -- MODIFIED: no ON DELETE CASCADE
    -- MISSING: CreatedDate and its default
    LegacyCode  varchar(10) NULL,                            -- EXTRA column
    CONSTRAINT CK_Users_Name CHECK (len(Name) > 0)
);
GO
-- MISSING: IX_Users_Email
CREATE TABLE dbo.Products
(
    Id    int           NOT NULL CONSTRAINT PK_Products PRIMARY KEY,
    Name  nvarchar(100) NOT NULL,
    Qty   int           NOT NULL,                            -- MODIFIED: column order (Qty before Price) -> needs rebuild
    Price decimal(18,2) NOT NULL,
    Total AS (Price * Qty)
);
GO
CREATE TABLE dbo.AuditLog
(
    LoggedAt datetime2 NOT NULL,
    Message  nvarchar(max) NULL
);
GO
CREATE TABLE dbo.OldStuff (Id int NOT NULL PRIMARY KEY);      -- EXTRA table
GO
-- EQUAL, formatting only: different case, brackets, layout and a trailing semicolon.
create view [dbo].[UsersView] as
    select u.Id, u.Name, r.Name as RoleName
    from dbo.Users as u join dbo.Roles as r on r.Id = u.RoleId;
GO
CREATE PROCEDURE dbo.GetUser
    @Id int
AS
    SET NOCOUNT ON;
    SELECT Id, Name FROM dbo.Users WHERE Id = @Id;           -- MODIFIED body: no Email
GO
CREATE PROCEDURE dbo.CountUsers
    @Count bigint OUTPUT                                     -- MODIFIED parameter type
AS
    SELECT @Count = COUNT(*) FROM dbo.Users;
GO
-- MISSING: dbo.FullPrice
CREATE FUNCTION dbo.UsersByRole (@RoleId int)
RETURNS TABLE
AS
RETURN SELECT Id, Name FROM dbo.Users WHERE RoleId = @RoleId;
GO
CREATE TRIGGER dbo.TR_Users_Audit ON dbo.Users AFTER INSERT, UPDATE
AS
    SET NOCOUNT ON;
    INSERT dbo.AuditLog (LoggedAt, Message) VALUES (sysutcdatetime(), N'Users changed');
GO
DISABLE TRIGGER dbo.TR_Users_Audit ON dbo.Users;              -- MODIFIED: disabled
GO
