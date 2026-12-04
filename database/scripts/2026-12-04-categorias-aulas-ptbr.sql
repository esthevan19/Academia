/*
  GymFlow - categorias oficiais de aulas coletivas
  Executar uma vez no banco após backup.
  Script idempotente: não remove nem renomeia categorias antigas e não altera aulas existentes.
*/
SET XACT_ABORT ON;
BEGIN TRANSACTION;

INSERT INTO dbo.Categories (CategoryName)
SELECT source.CategoryName
FROM (VALUES
    (N'Musculação'),
    (N'Treinamento funcional'),
    (N'Condicionamento físico'),
    (N'Avaliação física'),
    (N'Treinamento personalizado'),
    (N'Alongamento e mobilidade'),
    (N'Preparação física geral')
) AS source(CategoryName)
WHERE NOT EXISTS
(
    SELECT 1
    FROM dbo.Categories AS existing
    WHERE LTRIM(RTRIM(existing.CategoryName)) = source.CategoryName
);

COMMIT TRANSACTION;
