using ComplaintManagement.Infrastructure.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace ComplaintManagement.Infrastructure.Migrations;

[DbContext(typeof(ComplaintDbContext))]
[Migration("20261123143000_LinkLegacySubmittedComplaintsToWorkflow")]
public sealed class LinkLegacySubmittedComplaintsToWorkflow : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            SELECT c.[Id], c.[OrganizationId]
            INTO #UnlinkedSubmissions
            FROM [Complaints] c
            WHERE c.[WorkflowStateId] IS NULL AND c.[Status] = N'Submitted'
              AND c.[ResolvedAt] IS NULL AND c.[ClosedAt] IS NULL AND c.[LastReopenedAt] IS NULL
              AND NOT EXISTS (SELECT 1 FROM [ComplaintLifecycleHistory] h WHERE h.[ComplaintId] = c.[Id]);

            DECLARE @OrganizationId int, @InitialStateId int, @WorkflowId int;
            DECLARE @GraphName nvarchar(200), @Suffix int;
            DECLARE @States TABLE ([Id] int, [Code] nvarchar(100));
            DECLARE organizations CURSOR LOCAL FAST_FORWARD FOR
                SELECT DISTINCT [OrganizationId] FROM #UnlinkedSubmissions;
            OPEN organizations;
            FETCH NEXT FROM organizations INTO @OrganizationId;

            WHILE @@FETCH_STATUS = 0
            BEGIN
                SET @InitialStateId = NULL;
                SELECT TOP (1) @InitialStateId = s.[Id]
                FROM [WorkflowStates] s
                INNER JOIN [WorkflowDefinitions] w ON w.[Id] = s.[WorkflowDefinitionId]
                WHERE w.[OrganizationId] = @OrganizationId AND w.[IsActive] = 1
                  AND s.[IsInitial] = 1 AND s.[LifecycleStage] = N'Active' AND s.[Name] = N'Submitted'
                  AND NOT EXISTS (
                      SELECT 1 FROM [WorkflowStates] other
                      WHERE other.[WorkflowDefinitionId] = w.[Id] AND other.[IsInitial] = 1 AND other.[Id] <> s.[Id]
                  )
                ORDER BY w.[Id];

                IF @InitialStateId IS NULL
                BEGIN
                    SET @GraphName = N'Standard complaint workflow';
                    SET @Suffix = 2;
                    WHILE EXISTS (
                        SELECT 1 FROM [WorkflowDefinitions]
                        WHERE [OrganizationId] = @OrganizationId AND [Name] = @GraphName
                    )
                    BEGIN
                        SET @GraphName = CONCAT(N'Standard complaint workflow (', @Suffix, N')');
                        SET @Suffix = @Suffix + 1;
                    END;

                    INSERT INTO [WorkflowDefinitions] ([OrganizationId], [Name], [CreatedAt], [IsActive])
                    VALUES (@OrganizationId, @GraphName, SYSUTCDATETIME(), 1);
                    SET @WorkflowId = CONVERT(int, SCOPE_IDENTITY());

                    DELETE FROM @States;
                    INSERT INTO [WorkflowStates]
                        ([WorkflowDefinitionId], [Name], [Code], [LifecycleStage], [IsInitial], [IsFinal], [DisplayOrder])
                    OUTPUT inserted.[Id], inserted.[Code] INTO @States
                    VALUES
                        (@WorkflowId, N'Submitted', N'SUBMITTED', N'Active', 1, 0, 0),
                        (@WorkflowId, N'In progress', N'IN_PROGRESS', N'Active', 0, 0, 1),
                        (@WorkflowId, N'Resolved', N'RESOLVED', N'Resolved', 0, 0, 2),
                        (@WorkflowId, N'Closed', N'CLOSED', N'Closed', 0, 1, 3);

                    INSERT INTO [WorkflowTransitions] ([WorkflowDefinitionId], [FromStateId], [ToStateId], [Name])
                    SELECT @WorkflowId, source.[Id], target.[Id], edge.[Name]
                    FROM (VALUES
                        (N'SUBMITTED', N'IN_PROGRESS', N'Start work'),
                        (N'SUBMITTED', N'RESOLVED', N'Resolve'),
                        (N'IN_PROGRESS', N'RESOLVED', N'Resolve'),
                        (N'RESOLVED', N'CLOSED', N'Close'),
                        (N'RESOLVED', N'IN_PROGRESS', N'Reopen'),
                        (N'CLOSED', N'IN_PROGRESS', N'Reopen')
                    ) edge ([SourceCode], [TargetCode], [Name])
                    INNER JOIN @States source ON source.[Code] = edge.[SourceCode]
                    INNER JOIN @States target ON target.[Code] = edge.[TargetCode];

                    SELECT @InitialStateId = [Id] FROM @States WHERE [Code] = N'SUBMITTED';
                END;

                UPDATE c
                SET c.[WorkflowStateId] = @InitialStateId,
                    c.[PublicReference] = CASE WHEN c.[SubmittedByUserId] IS NOT NULL AND c.[PublicReference] IS NULL
                        THEN CONCAT(N'CMP-', CONVERT(varchar(32), CRYPT_GEN_RANDOM(16), 2))
                        ELSE c.[PublicReference] END
                FROM [Complaints] c
                INNER JOIN #UnlinkedSubmissions legacy ON legacy.[Id] = c.[Id]
                WHERE legacy.[OrganizationId] = @OrganizationId;

                FETCH NEXT FROM organizations INTO @OrganizationId;
            END;

            CLOSE organizations;
            DEALLOCATE organizations;
            DROP TABLE #UnlinkedSubmissions;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Preserve links and public references already used by complaint activity.
    }
}
