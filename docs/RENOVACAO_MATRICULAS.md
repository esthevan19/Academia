# Renovação de matrículas sem perda de histórico

A migration `20261119190000_AllowMembershipRenewals` foi integrada à `main`.
Ela substitui a chave composta antiga de `Memberships` por uma chave `Id`,
mantém os registros existentes e permite múltiplas contratações do mesmo plano.

## Publicação

A renovação depende da atualização coordenada do banco e da aplicação. Não publique
o código contra um banco que ainda não recebeu a migration.

Siga o procedimento atualizado em [DEPLOY_PRODUCAO_RUNASP.md](DEPLOY_PRODUCAO_RUNASP.md).
O workflow **MVC MonsterASP publish package** gera um artefato com:
- pacote MVC/API;
- script SQL idempotente gerado pelo EF Core para as migrations;
- script de inclusão das categorias em português;
- guia de implantação.

Antes da produção, faça backup verificável, compare `__EFMigrationsHistory`,
homologue em uma cópia do banco e mantenha `Database__ApplyMigrations=false`.

## Verificações funcionais

- Consultar matrículas antigas e confirmar que os registros continuam presentes.
- Renovar o mesmo plano depois do vencimento.
- Confirmar que o histórico mantém cada período.
- Testar o bloqueio de matrículas vigentes duplicadas.
- Conferir a mesma informação no MVC e no aplicativo.
