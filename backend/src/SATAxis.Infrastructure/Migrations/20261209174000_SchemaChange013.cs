using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SATAxis.Infrastructure.Migrations
{
    public partial class SchemaChange013 : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DECLARE @retired nvarchar(160) = N'SecurityAdministration.ManagePrivilegedAccess';
                DECLARE @writes TABLE ([PermissionKey] nvarchar(160) PRIMARY KEY);
                INSERT INTO @writes VALUES
                    (N'SysUser.Create'), (N'SysUser.UpdateAttributes'), (N'SysUser.Activate'),
                    (N'SysUser.Deactivate'), (N'SysUser.Delete'), (N'SysUser.UpdateAuthentication'),
                    (N'SysUser.UpdateSystemAssignments'),
                    (N'SysGroup.Create'), (N'SysGroup.UpdateAttributes'), (N'SysGroup.Activate'),
                    (N'SysGroup.Deactivate'), (N'SysGroup.Delete'), (N'SysGroup.UpdateSystemRoles'),
                    (N'SysRole.Create'), (N'SysRole.UpdateAttributes'), (N'SysRole.Activate'),
                    (N'SysRole.Deactivate'), (N'SysRole.Delete'), (N'SysRole.UpdateSystemPermissions');

                DECLARE @authorizedRoles TABLE ([RoleId] bigint PRIMARY KEY);
                INSERT INTO @authorizedRoles
                    SELECT [SysRoleId] FROM [sataxis].[SysRoleResourcePermission]
                    WHERE [PermissionKey] = @retired;

                -- Las asignaciones directas e internas se reúnen por usuario. Cada mapeo AD es
                -- un conjunto adicional que puede entrar o salir al iniciar otra sesión.
                DECLARE @assignments TABLE (
                    [Source] tinyint NOT NULL,
                    [SubjectId] bigint NOT NULL,
                    [RoleId] bigint NOT NULL,
                    PRIMARY KEY ([Source], [SubjectId], [RoleId])
                );
                WITH [Assignments] AS (
                    SELECT 0 AS [Source], [member].[SysUserId] AS [SubjectId], [member].[SysRoleId] AS [RoleId]
                    FROM [sataxis].[SysUserRole] AS [member]
                    WHERE [member].[IsDeleted] = 0
                    UNION
                    SELECT 0, [membership].[SysUserId], [groupRole].[SysRoleId]
                    FROM [sataxis].[SysUserGroup] AS [membership]
                    JOIN [sataxis].[SysGroup] AS [group] ON [group].[Id] = [membership].[SysGroupId]
                    JOIN [sataxis].[SysGroupRole] AS [groupRole] ON [groupRole].[SysGroupId] = [group].[Id]
                    WHERE [membership].[IsDeleted] = 0 AND [membership].[Source] = N'Internal'
                        AND [group].[IsDeleted] = 0 AND [group].[IsActive] = 1 AND [group].[CreationPending] = 0
                        AND [group].[GroupSource] = N'Internal' AND [groupRole].[IsDeleted] = 0
                    UNION
                    SELECT 1, [group].[Id], [groupRole].[SysRoleId]
                    FROM [sataxis].[SysGroup] AS [group]
                    JOIN [sataxis].[SysGroupRole] AS [groupRole] ON [groupRole].[SysGroupId] = [group].[Id]
                    WHERE [group].[IsDeleted] = 0 AND [group].[IsActive] = 1 AND [group].[CreationPending] = 0
                        AND [group].[GroupSource] = N'ActiveDirectory' AND [groupRole].[IsDeleted] = 0
                )
                INSERT INTO @assignments
                    SELECT a.[Source], a.[SubjectId], a.[RoleId]
                    FROM [Assignments] AS a
                    JOIN [sataxis].[SysRole] AS r ON r.[Id] = a.[RoleId]
                    WHERE r.[IsDeleted] = 0 AND r.[IsActive] = 1 AND r.[CreationPending] = 0
                        AND (a.[Source] = 1 OR EXISTS (
                            SELECT 1 FROM [sataxis].[SysUser] AS u
                            WHERE u.[Id] = a.[SubjectId] AND u.[IsDeleted] = 0
                                AND u.[IsActive] = 1 AND u.[CreationPending] = 0
                        ));

                DECLARE @authorizedSubjects TABLE (
                    [Source] tinyint NOT NULL, [SubjectId] bigint NOT NULL, PRIMARY KEY ([Source], [SubjectId])
                );
                INSERT INTO @authorizedSubjects
                    SELECT DISTINCT a.[Source], a.[SubjectId] FROM @assignments AS a
                    JOIN @authorizedRoles AS authorized ON authorized.[RoleId] = a.[RoleId];

                DECLARE @subjectGrants TABLE (
                    [Source] tinyint NOT NULL, [SubjectId] bigint NOT NULL,
                    [PermissionKey] nvarchar(160) NOT NULL, [Remains] int NOT NULL,
                    PRIMARY KEY ([Source], [SubjectId], [PermissionKey])
                );
                INSERT INTO @subjectGrants
                    SELECT a.[Source], a.[SubjectId], grantRow.[PermissionKey],
                        MAX(CASE WHEN authorized.[RoleId] IS NULL THEN 0 ELSE 1 END)
                    FROM @assignments AS a
                    JOIN [sataxis].[SysRoleResourcePermission] AS grantRow ON grantRow.[SysRoleId] = a.[RoleId]
                    JOIN @writes AS writes ON writes.[PermissionKey] = grantRow.[PermissionKey]
                    LEFT JOIN @authorizedRoles AS authorized ON authorized.[RoleId] = a.[RoleId]
                    GROUP BY a.[Source], a.[SubjectId], grantRow.[PermissionKey];

                -- Nunca convertir una concesión parcial en acceso efectivo. Si una combinación
                -- vigente puede perder acceso, se debe resolver antes de modificar la base.
                IF EXISTS (
                    SELECT 1
                    FROM @subjectGrants AS specific
                    JOIN @authorizedSubjects AS authority
                        ON (specific.[Source] = 1 OR authority.[Source] = 1
                            OR authority.[SubjectId] = specific.[SubjectId])
                    WHERE specific.[Remains] = 0 AND NOT EXISTS (
                        SELECT 1 FROM @subjectGrants AS retained
                        WHERE retained.[Source] = authority.[Source] AND retained.[SubjectId] = authority.[SubjectId]
                            AND retained.[PermissionKey] = specific.[PermissionKey] AND retained.[Remains] = 1
                    )
                )
                    THROW 51013, N'La base conserva permisos administrativos repartidos entre distintos roles. El retiro se detuvo para conservar el acceso efectivo; revise las asignaciones antes de actualizar.', 1;

                DELETE grants
                FROM [sataxis].[SysRoleResourcePermission] AS grants
                WHERE grants.[PermissionKey] = @retired OR (
                    EXISTS (SELECT 1 FROM @writes AS writes WHERE writes.[PermissionKey] = grants.[PermissionKey])
                    AND NOT EXISTS (SELECT 1 FROM @authorizedRoles AS roles WHERE roles.[RoleId] = grants.[SysRoleId])
                );
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Las concesiones descartadas no se restauran porque podrían habilitar accesos que ya se revocaron.
        }
    }
}
