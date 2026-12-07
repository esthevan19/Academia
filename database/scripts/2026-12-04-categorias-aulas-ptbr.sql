/*
  GymFlow - categorias oficiais de aulas coletivas
  Executar uma vez no banco após backup.
  Script idempotente: não remove nem renomeia categorias antigas e não altera aulas existentes.
*/
SET XACT_ABORT ON;
BEGIN TRANSACTION;

-- As novas modalidades em português ultrapassam o limite antigo de varchar(20).
-- Preserva o tipo, a nulabilidade e os dados existentes.
ALTER TABLE dbo.Categories
    ALTER COLUMN CategoryName varchar(80) NOT NULL;

INSERT INTO dbo.Categories (CategoryName)
SELECT source.CategoryName
FROM (VALUES
    ('Musculação'),
    ('Treinamento funcional'),
    ('Condicionamento físico'),
    ('Avaliação física'),
    ('Treinamento personalizado'),
    ('Alongamento e mobilidade'),
    ('Preparação física geral')
) AS source(CategoryName)
WHERE NOT EXISTS
(
    SELECT 1
    FROM dbo.Categories AS existing
    WHERE LTRIM(RTRIM(existing.CategoryName)) = source.CategoryName
);

COMMIT TRANSACTION;
