-- DB Compare sample "Source" database. Run against an empty database.
-- Together with target.sql it covers every difference type phase 1 detects.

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
    Name        nvarchar(100) NOT NULL,
    Email       nvarchar(200) NULL,
    RoleId      int NOT NULL CONSTRAINT FK_Users_Roles REFERENCES dbo.Roles (Id) ON DELETE CASCADE,
    CreatedDate datetime2(3) NOT NULL DEFAULT (sysutcdatetime()),
    CONSTRAINT CK_Users_Name CHECK (len(Name) > 0)
);
GO
CREATE INDEX IX_Users_Email ON dbo.Users (Email) INCLUDE (Name) WHERE Email IS NOT NULL;
GO
CREATE TABLE dbo.Products
(
    Id    int           NOT NULL CONSTRAINT PK_Products PRIMARY KEY,
    Name  nvarchar(100) NOT NULL,
    Price decimal(18,2) NOT NULL,
    Qty   int           NOT NULL,
    Total AS (Price * Qty)
);
GO
-- A heap with no primary key: exercises the "no row identity" warning.
CREATE TABLE dbo.AuditLog
(
    LoggedAt datetime2 NOT NULL,
    Message  nvarchar(max) NULL
);
GO
CREATE VIEW dbo.UsersView
AS
SELECT u.Id, u.Name, r.Name AS RoleName
FROM dbo.Users AS u
JOIN dbo.Roles AS r ON r.Id = u.RoleId;
GO
CREATE PROCEDURE dbo.GetUser
    @Id int
AS
    SET NOCOUNT ON;
    SELECT Id, Name, Email FROM dbo.Users WHERE Id = @Id;
GO
CREATE PROCEDURE dbo.CountUsers
    @Count int OUTPUT
AS
    SELECT @Count = COUNT(*) FROM dbo.Users;
GO
CREATE FUNCTION dbo.FullPrice (@Price decimal(18,2), @Qty int)
RETURNS decimal(18,2)
AS
BEGIN
    RETURN @Price * @Qty;
END
GO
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
