SET NOCOUNT ON;

IF OBJECT_ID(N'dbo.__EFMigrationsHistory', N'U') IS NULL
    THROW 50001, 'A tabela dbo.__EFMigrationsHistory não foi encontrada. Não execute o script de atualização antes de investigar o schema.', 1;

DECLARE @ExpectedMigrations TABLE
(
    MigrationId nvarchar(150) NOT NULL PRIMARY KEY
);

INSERT INTO @ExpectedMigrations (MigrationId)
VALUES
    (N'20251014085127_InitialCreate'),
    (N'20251111071634_ModifyPhotoColumnInMemberTable'),
    (N'20251112084805_AddIdentityTables'),
    (N'20260713182808_FixPhoneConstraint'),
    (N'20261117180000_AddStudentWorkouts'),
    (N'20261119190000_AllowMembershipRenewals'),
    (N'20261207180000_IncreaseCategoryNameLength'),
    (N'20261207193000_AddGymPhysicalAccess');

-- Relatório somente leitura: mostra quais migrations esperadas estão aplicadas ou pendentes.
SELECT
    expected.MigrationId,
    CASE WHEN applied.MigrationId IS NULL THEN N'PENDENTE' ELSE N'APLICADA' END AS Status
FROM @ExpectedMigrations AS expected
LEFT JOIN dbo.__EFMigrationsHistory AS applied
    ON applied.MigrationId = expected.MigrationId
ORDER BY expected.MigrationId;

-- Migrations existentes no banco que não pertencem à sequência conhecida precisam ser investigadas.
SELECT applied.MigrationId AS MigrationNaoReconhecida
FROM dbo.__EFMigrationsHistory AS applied
LEFT JOIN @ExpectedMigrations AS expected
    ON expected.MigrationId = applied.MigrationId
WHERE expected.MigrationId IS NULL
ORDER BY applied.MigrationId;

SELECT
    (SELECT COUNT(*) FROM dbo.__EFMigrationsHistory) AS TotalRegistradasNoBanco,
    (SELECT COUNT(*) FROM @ExpectedMigrations) AS TotalEsperadasNoCodigo,
    (SELECT COUNT(*)
     FROM @ExpectedMigrations AS expected
     LEFT JOIN dbo.__EFMigrationsHistory AS applied
       ON applied.MigrationId = expected.MigrationId
     WHERE applied.MigrationId IS NULL) AS TotalPendentes;
