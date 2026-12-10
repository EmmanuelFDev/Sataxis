using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Configuration;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Diagnostics;
using Microsoft.Extensions.Logging;

namespace SATAxis.Infrastructure.Data;

public sealed class SataxisDbContext : DbContext
{
    internal const string DefaultSchema = "sataxis";
    public DbSet<PersonAccessExclusion> PersonAccessExclusions => Set<PersonAccessExclusion>();
    [DbFunction("COMPRESS", IsBuiltIn = true)]
    public static byte[] CompressSnapshotForList(string snapshot)
        => throw new NotSupportedException("La compresión de snapshots sólo se ejecuta en SQL Server.");

    private readonly ICurrentSysUserService? _currentSysUser;
    internal ICurrentSysUserService? CurrentAuditActor => _currentSysUser;
    internal IConfigurationSecretProtector? ConfigurationSecrets { get; }
    internal ILogger? NotificationLogger { get; }
    internal long? CurrentActorId => _currentSysUser?.SysUserId;
    internal SATAxis.Infrastructure.Operations.BusinessApplicationDefinitionExecution? ApplicationDefinitionExecution { get; set; }

    internal SATAxis.Infrastructure.Operations.PersonDefinitionExecution? PersonDefinitionExecution { get; set; }
    internal bool DeferOrganizationalResults { get; set; }
    internal HashSet<Guid> DeferredOrganizationalResultTasks { get; } = [];

    public SataxisDbContext(
        DbContextOptions<SataxisDbContext> options,
        ICurrentSysUserService? currentSysUser = null,
        IConfigurationSecretProtector? configurationSecrets = null,
        ILoggerFactory? loggerFactory = null
    )
        : base(options)
    {
        _currentSysUser = currentSysUser;
        ConfigurationSecrets = configurationSecrets;
        NotificationLogger = loggerFactory?.CreateLogger("SATAxis.Notificaciones");
    }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
        => optionsBuilder.AddInterceptors(ReportReadBudget.Interceptor.Instance);

    public DbSet<SysUser> SysUsers => Set<SysUser>();
    public DbSet<SysDirectoryAuthorizationSession> SysDirectoryAuthorizationSessions => Set<SysDirectoryAuthorizationSession>();
    public DbSet<SysRole> SysRoles => Set<SysRole>();
    public DbSet<SysRoleResourcePermission> SysRoleResourcePermissions => Set<SysRoleResourcePermission>();
    public DbSet<SysUserRole> SysUserRoles => Set<SysUserRole>();
    public DbSet<SysGroup> SysGroups => Set<SysGroup>();
    public DbSet<SysUserGroup> SysUserGroups => Set<SysUserGroup>();
    public DbSet<SysGroupRole> SysGroupRoles => Set<SysGroupRole>();
    public DbSet<Company> Companies => Set<Company>();
    public DbSet<OrganizationUnitType> OrganizationUnitTypes => Set<OrganizationUnitType>();
    public DbSet<BusinessProcess> BusinessProcesses => Set<BusinessProcess>();
    public DbSet<OrganizationUnit> OrganizationUnits => Set<OrganizationUnit>();
    public DbSet<OrganizationUnitPosition> OrganizationUnitPositions => Set<OrganizationUnitPosition>();
    public DbSet<Position> Positions => Set<Position>();
    public DbSet<LaborRole> LaborRoles => Set<LaborRole>();
    public DbSet<CostCenter> CostCenters => Set<CostCenter>();
    public DbSet<Person> Persons => Set<Person>();
    public DbSet<AgileTribe> AgileTribes => Set<AgileTribe>();
    public DbSet<AgileTribeBusinessProcess> AgileTribeBusinessProcesses => Set<AgileTribeBusinessProcess>();
    public DbSet<AgileGuild> AgileGuilds => Set<AgileGuild>();
    public DbSet<AgileSquad> AgileSquads => Set<AgileSquad>();
    public DbSet<AgileChapter> AgileChapters => Set<AgileChapter>();
    public DbSet<AgileRole> AgileRoles => Set<AgileRole>();
    public DbSet<AgileStructureRoleConfiguration> AgileStructureRoleConfigurations => Set<AgileStructureRoleConfiguration>();
    public DbSet<PersonAgileRoleAssignment> PersonAgileRoleAssignments => Set<PersonAgileRoleAssignment>();
    public DbSet<AgileStructureRoleTechnicalRole> AgileStructureRoleTechnicalRoles => Set<AgileStructureRoleTechnicalRole>();
    public DbSet<AgileStructureRoleTechnicalPermission> AgileStructureRoleTechnicalPermissions => Set<AgileStructureRoleTechnicalPermission>();
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<AccountDiscoveryExecution> AccountDiscoveryExecutions => Set<AccountDiscoveryExecution>();
    public DbSet<AccountDiscoveryObservation> AccountDiscoveryObservations => Set<AccountDiscoveryObservation>();
    public DbSet<AccountOwnershipResolution> AccountOwnershipResolutions => Set<AccountOwnershipResolution>();
    public DbSet<AccountTechnicalConnection> AccountTechnicalConnections => Set<AccountTechnicalConnection>();
    public DbSet<ApplicationConnectorAccountRecipient> ApplicationConnectorAccountRecipients => Set<ApplicationConnectorAccountRecipient>();
    public DbSet<TechnicalPlatform> TechnicalPlatforms => Set<TechnicalPlatform>();
    public DbSet<TechnicalConnection> TechnicalConnections => Set<TechnicalConnection>();
    public DbSet<TechnicalConnectionParameter> TechnicalConnectionParameters => Set<TechnicalConnectionParameter>();
    public DbSet<BusinessApplication> BusinessApplications => Set<BusinessApplication>();
    public DbSet<BusinessApplicationBusinessProcess> BusinessApplicationBusinessProcesses => Set<BusinessApplicationBusinessProcess>();
    public DbSet<BusinessApplicationConnector> BusinessApplicationConnectors => Set<BusinessApplicationConnector>();
    public DbSet<TechnicalAccessResource> TechnicalAccessResources => Set<TechnicalAccessResource>();
    public DbSet<AccessGovernancePolicy> AccessGovernancePolicies => Set<AccessGovernancePolicy>();
    public DbSet<ActionGovernancePolicy> ActionGovernancePolicies => Set<ActionGovernancePolicy>();
    public DbSet<ActionGovernancePolicyOperation> ActionGovernancePolicyOperations => Set<ActionGovernancePolicyOperation>();
    public DbSet<TechnicalRole> TechnicalRoles => Set<TechnicalRole>();
    public DbSet<TechnicalPermission> TechnicalPermissions => Set<TechnicalPermission>();
    public DbSet<TechnicalPermissionOperation> TechnicalPermissionOperations => Set<TechnicalPermissionOperation>();
    public DbSet<TechnicalRoleOperation> TechnicalRoleOperations => Set<TechnicalRoleOperation>();
    public DbSet<TechnicalRolePermission> TechnicalRolePermissions => Set<TechnicalRolePermission>();
    public DbSet<TechnicalRoleComposition> TechnicalRoleCompositions => Set<TechnicalRoleComposition>();
    public DbSet<AccountTechnicalPermissionAssignment> AccountTechnicalPermissionAssignments => Set<AccountTechnicalPermissionAssignment>();
    public DbSet<AccountTechnicalPermissionAssignmentSource> AccountTechnicalPermissionAssignmentSources => Set<AccountTechnicalPermissionAssignmentSource>();
    public DbSet<AccountTechnicalRoleAssignment> AccountTechnicalRoleAssignments => Set<AccountTechnicalRoleAssignment>();
    public DbSet<AccountTechnicalRoleAssignmentSource> AccountTechnicalRoleAssignmentSources => Set<AccountTechnicalRoleAssignmentSource>();
    public DbSet<PersonOrganizationalAssignment> PersonOrganizationalAssignments => Set<PersonOrganizationalAssignment>();
    public DbSet<PersonOrganizationalMovement> PersonOrganizationalMovements => Set<PersonOrganizationalMovement>();
    public DbSet<PersonAdditionalLaborRoleAssignment> PersonAdditionalLaborRoleAssignments => Set<PersonAdditionalLaborRoleAssignment>();
    public DbSet<PositionLaborRole> PositionLaborRoles => Set<PositionLaborRole>();
    public DbSet<OrganizationUnitPositionLaborRole> OrganizationUnitPositionLaborRoles => Set<OrganizationUnitPositionLaborRole>();
    public DbSet<LaborRoleTechnicalRoleRequirement> LaborRoleTechnicalRoleRequirements => Set<LaborRoleTechnicalRoleRequirement>();
    public DbSet<LaborRoleTechnicalPermissionRequirement> LaborRoleTechnicalPermissionRequirements => Set<LaborRoleTechnicalPermissionRequirement>();
    public DbSet<MatrixGroup> MatrixGroups => Set<MatrixGroup>();
    public DbSet<SecurityMatrix> SecurityMatrices => Set<SecurityMatrix>();
    public DbSet<SecurityMatrixVersion> SecurityMatrixVersions => Set<SecurityMatrixVersion>();
    public DbSet<SecurityMatrixRow> SecurityMatrixRows => Set<SecurityMatrixRow>();
    public DbSet<MatrixTemplate> MatrixTemplates => Set<MatrixTemplate>();
    public DbSet<MatrixTemplateField> MatrixTemplateFields => Set<MatrixTemplateField>();
    public DbSet<SecurityMatrixApproval> SecurityMatrixApprovals => Set<SecurityMatrixApproval>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<SystemParameter> SystemParameters => Set<SystemParameter>();

    public DbSet<MatrixImportBatch> MatrixImportBatches => Set<MatrixImportBatch>();
    public DbSet<MatrixImportFile> MatrixImportFiles => Set<MatrixImportFile>();
    public DbSet<MatrixImportRow> MatrixImportRows => Set<MatrixImportRow>();
    public DbSet<MatrixImportWarning> MatrixImportWarnings => Set<MatrixImportWarning>();
    public DbSet<MatrixImportCommit> MatrixImportCommits => Set<MatrixImportCommit>();
    public DbSet<MatrixImportChange> MatrixImportChanges => Set<MatrixImportChange>();
    public DbSet<Connector> Connectors => Set<Connector>();
    public DbSet<ConnectorOperationConfiguration> ConnectorOperationConfigurations => Set<ConnectorOperationConfiguration>();
    public DbSet<ConnectorRun> ConnectorRuns => Set<ConnectorRun>();
    public DbSet<ConnectorRunLog> ConnectorRunLogs => Set<ConnectorRunLog>();
    public DbSet<ConnectorRawSnapshot> ConnectorRawSnapshots => Set<ConnectorRawSnapshot>();
    public DbSet<DetectedIdentity> DetectedIdentities => Set<DetectedIdentity>();
    public DbSet<DetectedAccount> DetectedAccounts => Set<DetectedAccount>();
    public DbSet<DetectedTechnicalAccess> DetectedTechnicalAccesses => Set<DetectedTechnicalAccess>();
    public DbSet<ConnectorSyncError> ConnectorSyncErrors => Set<ConnectorSyncError>();
    public DbSet<ConnectorSyncWarning> ConnectorSyncWarnings => Set<ConnectorSyncWarning>();
    public DbSet<AccessReconciliationRun> AccessReconciliationRuns => Set<AccessReconciliationRun>();
    public DbSet<AccessReconciliationResult> AccessReconciliationResults => Set<AccessReconciliationResult>();
    public DbSet<AccessDeviation> AccessDeviations => Set<AccessDeviation>();
    public DbSet<AccessDeviationCase> AccessDeviationCases => Set<AccessDeviationCase>();
    public DbSet<AccessDeviationDetection> AccessDeviationDetections => Set<AccessDeviationDetection>();
    public DbSet<CertificationCampaign> CertificationCampaigns => Set<CertificationCampaign>();
    public DbSet<CertificationCampaignRun> CertificationCampaignRuns => Set<CertificationCampaignRun>();
    public DbSet<CertificationItem> CertificationItems => Set<CertificationItem>();
    public DbSet<CertificationItemAnnotation> CertificationItemAnnotations => Set<CertificationItemAnnotation>();
    public DbSet<CertificationCampaignEvent> CertificationCampaignEvents => Set<CertificationCampaignEvent>();
    public DbSet<AccessPolicyException> AccessPolicyExceptions => Set<AccessPolicyException>();
    public DbSet<AccessRemediationTask> AccessRemediationTasks => Set<AccessRemediationTask>();
    public DbSet<AccessRemediationTaskOrigin> AccessRemediationTaskOrigins => Set<AccessRemediationTaskOrigin>();
    public DbSet<AccessRemediationApproval> AccessRemediationApprovals => Set<AccessRemediationApproval>();
    public DbSet<AccessRemediationEvidence> AccessRemediationEvidences => Set<AccessRemediationEvidence>();
    public DbSet<SapRoleWriteAttempt> SapRoleWriteAttempts => Set<SapRoleWriteAttempt>();
    public DbSet<ReportDefinition> ReportDefinitions => Set<ReportDefinition>();
    public DbSet<ReportRun> ReportRuns => Set<ReportRun>();
    public DbSet<ScheduledJob> ScheduledJobs => Set<ScheduledJob>();
    public DbSet<ScheduledJobRun> ScheduledJobRuns => Set<ScheduledJobRun>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<NotificationOccurrence> NotificationOccurrences => Set<NotificationOccurrence>();
    public DbSet<NotificationFollowUp> NotificationFollowUps => Set<NotificationFollowUp>();
    public DbSet<UserNotification> UserNotifications => Set<UserNotification>();
    public DbSet<NotificationBulkOperation> NotificationBulkOperations => Set<NotificationBulkOperation>();
    public DbSet<ApprovalWorkflow> ApprovalWorkflows => Set<ApprovalWorkflow>();
    public DbSet<ApprovalWorkflowDecision> ApprovalWorkflowDecisions => Set<ApprovalWorkflowDecision>();
    public DbSet<ExecutionQueueItem> ExecutionQueueItems => Set<ExecutionQueueItem>();
    public DbSet<ModelChangeRequest> ModelChangeRequests => Set<ModelChangeRequest>();
    public DbSet<ModelChangeSnapshot> ModelChangeSnapshots => Set<ModelChangeSnapshot>();
    public DbSet<ModelChangeAttempt> ModelChangeAttempts => Set<ModelChangeAttempt>();
    public DbSet<ExecutionQueueItemResource> ExecutionQueueItemResources => Set<ExecutionQueueItemResource>();
    public DbSet<AccessChangeEntitySnapshot> AccessChangeEntitySnapshots => Set<AccessChangeEntitySnapshot>();
    public DbSet<PlatformAccessChangeEvidence> PlatformAccessChangeEvidence => Set<PlatformAccessChangeEvidence>();
    public DbSet<ExecutionQueueItemLog> ExecutionQueueItemLogs => Set<ExecutionQueueItemLog>();
    public DbSet<WorkerNode> WorkerNodes => Set<WorkerNode>();
    public DbSet<WorkerControlCommand> WorkerControlCommands => Set<WorkerControlCommand>();
    public DbSet<AutomatedRemediationRun> AutomatedRemediationRuns => Set<AutomatedRemediationRun>();
    public DbSet<SoDRule> SoDRules => Set<SoDRule>();
    public DbSet<SoDViolation> SoDViolations => Set<SoDViolation>();
    public DbSet<CertificationEvidencePackage> CertificationEvidencePackages => Set<CertificationEvidencePackage>();
    public DbSet<CertificationEvidencePackageItem> CertificationEvidencePackageItems => Set<CertificationEvidencePackageItem>();

    protected override void OnModelCreating(
        ModelBuilder modelBuilder
    )
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.HasDefaultSchema(DefaultSchema);

        modelBuilder.ApplyConfigurationsFromAssembly(typeof(SataxisDbContext).Assembly);

        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            if (typeof(BaseEntity).IsAssignableFrom(entityType.ClrType))
            {
                var entityBuilder = modelBuilder.Entity(entityType.ClrType);
                var createdAt = entityBuilder
                    .Property<DateTimeOffset>(nameof(BaseEntity.CreatedAt));
                if (createdAt.Metadata.GetDefaultValueSql() is null)
                {
                    createdAt.HasDefaultValueSql("SYSUTCDATETIME()");
                }
                entityBuilder.Property<bool>(nameof(BaseEntity.IsDeleted)).HasDefaultValue(false);
                entityBuilder.Property<byte[]>(nameof(BaseEntity.RowVersion)).IsRowVersion();
                entityBuilder.HasQueryFilter(CreateSoftDeleteFilter(entityType.ClrType));

                ConfigureAuditForeignKey(entityBuilder, entityType.ClrType, nameof(BaseEntity.CreatedBySysUserId));
                ConfigureAuditForeignKey(entityBuilder, entityType.ClrType, nameof(BaseEntity.UpdatedBySysUserId));
                ConfigureAuditForeignKey(entityBuilder, entityType.ClrType, nameof(BaseEntity.DeletedBySysUserId));
            }
            if (typeof(PublicEntity).IsAssignableFrom(entityType.ClrType))
            {
                modelBuilder.Entity(entityType.ClrType).Property<Guid>(nameof(PublicEntity.PublicId)).HasDefaultValueSql("NEWID()");
                modelBuilder.Entity(entityType.ClrType).HasIndex(nameof(PublicEntity.PublicId)).IsUnique();
            }
        }

        // Un alta reservada sólo pertenece al circuito de administración y aprobación.
        // Los selectores y las referencias de negocio no pueden usarla antes de aplicar.
        modelBuilder.Entity<Person>().Property(x => x.CreationPending).HasDefaultValue(false);
        modelBuilder.Entity<Person>().HasQueryFilter(person => !person.IsDeleted && !person.CreationPending);
        modelBuilder.Entity<SysUser>().Property(x => x.CreationPending).HasDefaultValue(false);
        modelBuilder.Entity<SysUser>().HasQueryFilter(entity => !entity.IsDeleted && !entity.CreationPending);
        modelBuilder.Entity<CertificationCampaign>().Property(x => x.CreationPending).HasDefaultValue(false);
        modelBuilder.Entity<CertificationCampaign>().HasQueryFilter(entity => !entity.IsDeleted && !entity.CreationPending);
        modelBuilder.Entity<SecurityMatrix>().Property(x => x.CreationPending).HasDefaultValue(false);
        modelBuilder.Entity<SecurityMatrix>().HasQueryFilter(entity => !entity.IsDeleted && !entity.CreationPending);
        modelBuilder.Entity<MatrixGroup>().Property(x => x.CreationPending).HasDefaultValue(false);
        modelBuilder.Entity<MatrixGroup>().HasQueryFilter(entity => !entity.IsDeleted && !entity.CreationPending);
        modelBuilder.Entity<MatrixTemplate>().Property(x => x.CreationPending).HasDefaultValue(false);
        modelBuilder.Entity<MatrixTemplate>().HasQueryFilter(entity => !entity.IsDeleted && !entity.CreationPending);
        modelBuilder.Entity<SoDRule>().Property(x => x.CreationPending).HasDefaultValue(false);
        modelBuilder.Entity<SoDRule>().HasQueryFilter(entity => !entity.IsDeleted && !entity.CreationPending);
        modelBuilder.Entity<Company>().HasQueryFilter(company => !company.IsDeleted && !company.CreationPending);
        modelBuilder.Entity<SysGroup>().HasQueryFilter(group => !group.IsDeleted && !group.CreationPending);
        modelBuilder.Entity<SysRole>().HasQueryFilter(role => !role.IsDeleted && !role.CreationPending);
        modelBuilder.Entity<Connector>().HasQueryFilter(connector => !connector.IsDeleted && !connector.CreationPending);
        modelBuilder.Entity<TechnicalConnection>().HasQueryFilter(connection => !connection.IsDeleted && !connection.CreationPending);

        foreach (var entityType in modelBuilder.Model.GetEntityTypes()
                     .Where(entityType => !entityType.IsOwned() && entityType.BaseType is null))
        {
            entityType.SetTableName(entityType.ClrType.Name);
            entityType.SetSchema(DefaultSchema);
        }
    }

    private static LambdaExpression CreateSoftDeleteFilter(
        Type entityType
    )
    {
        var parameter = Expression.Parameter(entityType, "e");
        var propertyMethod = typeof(EF).GetMethod(nameof(EF.Property))!.MakeGenericMethod(typeof(bool));
        var isDeletedProperty = Expression.Call(propertyMethod, parameter, Expression.Constant(nameof(BaseEntity.IsDeleted)));
        var compareExpression = Expression.MakeBinary(ExpressionType.Equal, isDeletedProperty, Expression.Constant(false));
        return Expression.Lambda(compareExpression, parameter);
    }

    private static void ConfigureAuditForeignKey(
        Microsoft.EntityFrameworkCore.Metadata.Builders.EntityTypeBuilder entityBuilder,
        Type entityType,
        string propertyName
    )
    {
        entityBuilder.HasOne(typeof(SysUser))
            .WithMany()
            .HasForeignKey(propertyName)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName($"FK_{entityType.Name}_SysUser_{propertyName}");
    }


    /// <summary>
    /// Elimina físicamente entidades previamente identificadas por un proceso
    /// administrativo o de ciclo de vida controlado. El llamador debe validar
    /// previamente la política de eliminación y registrar su evidencia de auditoría.
    /// </summary>
    internal Task<int> HardDeleteAsync<TEntity>(IReadOnlyCollection<long> ids, CancellationToken cancellationToken = default)
        where TEntity : class => EditableAggregateLinkDeletion.ExecuteAsync<TEntity>(this, ids,
            ct => typeof(TEntity) == typeof(ActionGovernancePolicy) && Database.IsRelational()
                ? SataxisEfTransaction.ExecuteAsync(this, token => HardDeleteCoreAsync<TEntity>(ids, token), ct)
                : HardDeleteCoreAsync<TEntity>(ids, ct), cancellationToken);

    private async Task<int> HardDeleteCoreAsync<TEntity>(
        IReadOnlyCollection<long> ids,
        CancellationToken cancellationToken = default
    )
        where TEntity : class
    {
        if (ids.Count == 0)
        {
            return 0;
        }

        var affected = 0;
        foreach (var batch in ids.Distinct().Chunk(900))
        {
            if (typeof(TEntity) == typeof(PersonOrganizationalAssignment) || typeof(TEntity) == typeof(PersonAgileRoleAssignment))
                await Services.AccessExclusionRules.DiscardAsync(this, batch,
                    typeof(TEntity) == typeof(PersonAgileRoleAssignment), cancellationToken);
            if (typeof(TEntity) == typeof(ActionGovernancePolicy))
                await RemoveActionGovernancePolicyOperationsAsync(batch, cancellationToken);
            if (Database.IsRelational())
            {
                affected += await Set<TEntity>()
                    .IgnoreQueryFilters()
                    .Where(entity => batch.Contains(EF.Property<long>(entity, "Id")))
                    .ExecuteDeleteAsync(cancellationToken);
                continue;
            }

            var rows = await Set<TEntity>()
                .IgnoreQueryFilters()
                .Where(entity => batch.Contains(EF.Property<long>(entity, "Id")))
                .ToListAsync(cancellationToken);
            if (rows.Count == 0)
            {
                continue;
            }

            Set<TEntity>().RemoveRange(rows);
            // Llamar a la implementación base evita que el interceptor de
            // borrado lógico convierta esta operación administrativa en UPDATE.
            await base.SaveChangesAsync(acceptAllChangesOnSuccess: true, cancellationToken);
            // SaveChanges también cuenta snapshots u otros cambios pendientes.
            // El contrato de HardDelete devuelve sólo las filas eliminadas.
            affected += rows.Count;
        }

        return affected;
    }

    private async Task RemoveActionGovernancePolicyOperationsAsync(long[] policyIds, CancellationToken cancellationToken)
    {
        var operations = ActionGovernancePolicyOperations.IgnoreQueryFilters()
            .Where(operation => policyIds.Contains(operation.PolicyId));
        if (Database.IsRelational())
            await operations.ExecuteDeleteAsync(cancellationToken);
        else
            RemoveRange(await operations.ToListAsync(cancellationToken));
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) =>
        SaveChangesAsync(true, cancellationToken);

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        // Los productores leen el alcance antes del INSERT/UPDATE. Esa lectura y
        // la publicación deben compartir la transacción y el bloqueo de la operación.
        if (Database.IsSqlServer() && Database.CurrentTransaction is null
            && (NotificationPublicationPersistence.NeedsResultTransaction(this)
                || NotificationEmailPreparation.NeedsTransaction(this)))
            return await SataxisEfTransaction.ExecuteAsync(this,
                ct => SaveChangesAsync(acceptAllChangesOnSuccess, ct), cancellationToken,
                retryOperation: false, preserveTrackingOnConcurrencyFailure: true);
        using var saveMeasurement = IdentityPersistencePerformanceScope.Measure(this, "guardado");
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await PrepareVersionsAsync(cancellationToken).ConfigureAwait(false);
                using (var phase = IdentityPersistencePerformanceScope.Measure(this, "reglas.auditoria"))
                {
                    ApplyAuditFields();
                    phase?.Complete();
                }
                // La auditoría ya detectó el borrador. Enumerar Entries en cada productor
                // no debe volver a recorrer todo el grafo de Cuentas. EF detectará las
                // modificaciones derivadas en la selección de políticas y el guardado.
                var notificationDetection = ChangeTracker.AutoDetectChangesEnabled;
                bool refreshApprovals;
                try
                {
                    ChangeTracker.AutoDetectChangesEnabled = false;
                    await PersonCreationPendingPersistence.ValidateAsync(this, cancellationToken).ConfigureAwait(false);
                    await ChangeReferenceNamePersistence.PrepareAsync(this, cancellationToken).ConfigureAwait(false);
                    await ApprovalWorkflowPersistence.PrepareAsync(this, cancellationToken).ConfigureAwait(false);
                    await NotificationPublicationPersistence.PrepareAsync(this, cancellationToken).ConfigureAwait(false);
                    refreshApprovals = acceptAllChangesOnSuccess && ApprovalContinuityPersistence.HasRelevantChanges(this);
                }
                finally { ChangeTracker.AutoDetectChangesEnabled = notificationDetection; }
                if (refreshApprovals)
                {
                    async Task<int> PersistContinuityAsync(CancellationToken ct)
                    {
                        if (HasPolicyChanges()) await ValidateMeasuredAsync(ct).ConfigureAwait(false);
                        var count = await SaveMeasuredAsync(true, ct).ConfigureAwait(false);
                        try
                        {
                            await ApprovalContinuityPersistence.RefreshAsync(this, ct).ConfigureAwait(false);
                            if (!ChangeTracker.HasChanges()) return count;
                            ApplyAuditFields();
                            await NotificationPublicationPersistence.PrepareAsync(this, ct).ConfigureAwait(false);
                            return count + await SaveMeasuredAsync(true, ct).ConfigureAwait(false);
                        }
                        catch
                        {
                            // El primer lote ya fue aceptado en memoria. Si se revierte su
                            // transacción, sólo se puede reintentar la operación completa.
                            ChangeTracker.Clear();
                            throw;
                        }
                    }
                    var refreshed = Database.IsRelational()
                        ? await SataxisEfTransaction.ExecuteAsync(this, PersistContinuityAsync, cancellationToken,
                            System.Data.IsolationLevel.Serializable, retryOperation: false,
                            preserveTrackingOnConcurrencyFailure: true).ConfigureAwait(false)
                        : await PersistContinuityAsync(cancellationToken).ConfigureAwait(false);
                    saveMeasurement?.Complete(refreshed);
                    return refreshed;
                }
                bool noRelevantChanges;
                using (var phase = IdentityPersistencePerformanceScope.Measure(this, "reglas.seleccionpoliticas"))
                {
                    noRelevantChanges = !HasPolicyChanges();
                    phase?.Complete();
                }
                if (noRelevantChanges)
                {
                    var result = await SaveMeasuredAsync(acceptAllChangesOnSuccess, cancellationToken).ConfigureAwait(false);
                    saveMeasurement?.Complete(result);
                    return result;
                }

                if (!Database.IsRelational() || Database.CurrentTransaction is not null)
                {
                    await ValidateMeasuredAsync(cancellationToken).ConfigureAwait(false);
                    var result = await SaveMeasuredAsync(acceptAllChangesOnSuccess, cancellationToken).ConfigureAwait(false);
                    saveMeasurement?.Complete(result);
                    return result;
                }

                var saved = await Database.CreateExecutionStrategy().ExecuteAsync(async () =>
                {
                    using var begin = IdentityPersistencePerformanceScope.Measure(this, "transaccion.inicio");
                    await using var transaction = await Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
                    begin?.Complete();
                    begin?.Dispose();
                    await ValidateMeasuredAsync(cancellationToken).ConfigureAwait(false);
                    var result = await SaveMeasuredAsync(false, cancellationToken).ConfigureAwait(false);
                    using (var commit = IdentityPersistencePerformanceScope.Measure(this, "transaccion.commit"))
                    {
                        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                        commit?.Complete();
                    }
                    using (var accept = IdentityPersistencePerformanceScope.Measure(this, "aceptacion"))
                    {
                        if (acceptAllChangesOnSuccess) ChangeTracker.AcceptAllChanges();
                        accept?.Complete();
                    }
                    return result;
                }).ConfigureAwait(false);
                saveMeasurement?.Complete(saved);
                return saved;
            }
            catch (DbUpdateConcurrencyException exception)
            {
                using var rebase = IdentityPersistencePerformanceScope.Measure(this, "concurrencia");
                if (attempt >= 2 || !Database.IsSqlServer() || Database.CurrentTransaction is not null
                    || !await AccountIdentityRevisionPersistence.RebaseIdentityOnlyConflictAsync(exception, cancellationToken))
                {
                    await DbUpdateConcurrencyDiagnosticCapture.CaptureAndAttachAsync(exception, cancellationToken);
                    throw;
                }
                rebase?.Complete();
            }
        }
    }

    private async Task PrepareVersionsAsync(CancellationToken cancellationToken)
    {
        var automaticDetection = ChangeTracker.AutoDetectChangesEnabled;
        try
        {
            using (var phase = IdentityPersistencePerformanceScope.Measure(this, "reglas.versionaplicacion"))
            {
                // Estas cuatro reglas leen los vínculos ya detectados; sólo escriben
                // fechas y revisiones. Los padres de modelo/origen marcan sus propiedades
                // modificadas explícitamente, sin crear cambios de vínculos entre reglas.
                if (automaticDetection) ChangeTracker.DetectChanges();
                ChangeTracker.AutoDetectChangesEnabled = false;
                await BusinessApplicationVersionPersistence.TouchChangedParentsAsync(this, cancellationToken).ConfigureAwait(false);
                phase?.Complete();
            }
            using (var phase = IdentityPersistencePerformanceScope.Measure(this, "reglas.versionmodelo"))
            {
                await EditableModelVersionPersistence.TouchChangedParentsAsync(this, cancellationToken).ConfigureAwait(false);
                phase?.Complete();
            }
            using (var phase = IdentityPersistencePerformanceScope.Measure(this, "reglas.revisionorigen"))
            {
                await AccountSourceRevisionPersistence.ApplyAsync(this, cancellationToken).ConfigureAwait(false);
                phase?.Complete();
            }
            using (var phase = IdentityPersistencePerformanceScope.Measure(this, "reglas.revisionidentidad"))
            {
                await AccountIdentityRevisionPersistence.TouchConnectionIdentitiesAsync(this, cancellationToken).ConfigureAwait(false);
                phase?.Complete();
            }
        }
        finally
        {
            // IdentityRevision sí puede dejar una Cuenta modificada sólo en memoria.
            // La auditoría debe detectarla; políticas y EF conservan sus detecciones.
            // Restaurar también ante errores/cancelación y antes de reintentar concurrencia.
            ChangeTracker.AutoDetectChangesEnabled = automaticDetection;
        }
    }

    private bool HasPolicyChanges()
    {
        // Las tres comprobaciones sólo leen el contexto. Comparten una detección,
        // después de la auditoría; las validaciones y el guardado conservan las suyas.
        var automaticDetection = ChangeTracker.AutoDetectChangesEnabled;
        if (automaticDetection) ChangeTracker.DetectChanges();
        try
        {
            ChangeTracker.AutoDetectChangesEnabled = false;
            return PersonFunctionPolicyPersistence.HasRelevantChanges(this)
                || TechnicalPlatformContextPersistence.HasRelevantChanges(this)
                || AccessDeviationTrackingPersistence.HasChanges(this);
        }
        finally { ChangeTracker.AutoDetectChangesEnabled = automaticDetection; }
    }

    private async Task<int> SaveMeasuredAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken)
    {
        // Incluye detección de cambios, comandos y aceptación de EF; no equivale a tiempo SQL puro.
        using var phase = IdentityPersistencePerformanceScope.Measure(this, "ef");
        var result = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken).ConfigureAwait(false);
        phase?.Complete(result);
        return result;
    }

    private async Task ValidateMeasuredAsync(CancellationToken cancellationToken)
    {
        using (var phase = IdentityPersistencePerformanceScope.Measure(this, "reglas.persona"))
        {
            await PersonFunctionPolicyPersistence.ValidateChangesAsync(this, cancellationToken).ConfigureAwait(false);
            phase?.Complete();
        }
        using (var phase = IdentityPersistencePerformanceScope.Measure(this, "reglas.plataforma"))
        {
            await TechnicalPlatformContextPersistence.ValidateChangesAsync(this, cancellationToken).ConfigureAwait(false);
            phase?.Complete();
        }
        using (var phase = IdentityPersistencePerformanceScope.Measure(this, "reglas.desvios"))
        {
            await AccessDeviationTrackingPersistence.ApplyAsync(this, cancellationToken).ConfigureAwait(false);
            phase?.Complete();
        }
        using (var phase = IdentityPersistencePerformanceScope.Measure(this, "reglas.auditoria"))
        {
            ApplyAuditFields();
            phase?.Complete();
        }
    }

    public override int SaveChanges() => SaveChanges(true);

    public override int SaveChanges(bool acceptAllChangesOnSuccess) =>
        SaveChangesAsync(acceptAllChangesOnSuccess).GetAwaiter().GetResult();

    private void ApplyAuditFields()
    {
        var now = DateTimeOffset.UtcNow;
        var sysUserId = _currentSysUser?.SysUserId;

        foreach (var entry in ChangeTracker.Entries<BaseEntity>())
        {
            if (entry.Entity is Account account
                && entry.State is EntityState.Added or EntityState.Modified)
            {
                account.NormalizeUsername();
            }

            switch (entry.State)
            {
                case EntityState.Added:
                    entry.Entity.CreatedAt = now;
                    entry.Entity.CreatedBySysUserId ??= sysUserId;
                    break;
                case EntityState.Modified
                    when entry.Entity.IsDeleted
                         && !entry.Property(x => x.IsDeleted).OriginalValue:
                    entry.Entity.DeletedAt = now;
                    entry.Entity.DeletedBySysUserId ??= sysUserId;
                    break;
                case EntityState.Modified:
                    entry.Entity.UpdatedAt = now;
                    if (sysUserId.HasValue)
                    {
                        entry.Entity.UpdatedBySysUserId = sysUserId;
                    }
                    break;
                case EntityState.Deleted:
                    entry.State = EntityState.Modified;
                    entry.Entity.IsDeleted = true;
                    entry.Entity.DeletedAt = now;
                    entry.Entity.DeletedBySysUserId ??= sysUserId;
                    break;
            }

            if (entry.Entity is Account changedAccount)
                AccountIdentityRevisionPersistence.Apply(entry, changedAccount);
            if (entry.Entity is Person changedPerson)
                PersonAccountNameRevisionPersistence.Apply(entry, changedPerson);
            if (entry.Entity is ActionGovernancePolicy policy && entry.State is EntityState.Added or EntityState.Modified)
            {
                if (entry.State == EntityState.Added && policy.Operations.Count == 0)
                    policy.Operations.Add(new ActionGovernancePolicyOperation { OperationType = policy.OperationType });

                var activeEntityType = !policy.IsDeleted && policy.Status == GovernancePolicyStatuses.Active ? policy.EntityType : null;
                foreach (var operation in policy.Operations)
                    operation.ActiveEntityType = activeEntityType;
            }
        }
    }
}
