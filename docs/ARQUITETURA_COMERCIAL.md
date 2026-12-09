# Decisão de arquitetura: isolamento comercial por academia

- **Status:** adotada para a primeira versão comercial
- **Data:** 09/12/2026
- **Escopo:** publicação inicial do GymFlow em academias clientes

## Contexto

O GymFlow possui uma aplicação MVC/API e um banco SQL Server por implantação. O código ainda não implementa isolamento multi-tenant em todas as entidades, consultas, usuários, anexos, auditoria, reservas e rotas.

Adicionar apenas um campo `AcademyId` não seria suficiente: um único endpoint sem filtro poderia expor dados de outra academia. A implementação de SaaS compartilhado exige resolução confiável de tenant, filtros globais, validações explícitas, FKs compostas, escopo de Identity, arquivos segregados, testes cruzados e migração de todos os registros existentes.

## Decisão

Para a primeira versão comercial, **cada academia terá uma implantação independente do GymFlow e um banco SQL Server exclusivo**. A mesma versão do código pode ser vendida para vários clientes, mas nenhuma instalação compartilhará banco ou identidade com outra academia.

Para cada cliente, provisionar:

1. Um banco SQL Server exclusivo e uma connection string própria.
2. Um site/instância do GymFlow com domínio HTTPS próprio.
3. Um `Jwt__Key` aleatório, exclusivo e guardado como segredo do ambiente.
4. Um key ring de Data Protection isolado da instalação, usando o armazenamento padrão seguro do IIS ou um repositório privado persistente indicado pelo provedor.
5. Um diretório de uploads privado da instalação, com backup e permissões restritas.
6. Backups e processo de restauração testados por cliente.
7. `Database__ApplyMigrations=false` em produção; migrações somente após backup restaurável, homologação e plano de rollback.

## Consequências

- A separação de dados é garantida pelo banco/instância independentes, não por filtros de consulta incompletos.
- O produto pode atender mais de uma academia por meio de instalações separadas.
- Não há painel central de administração, faturamento ou gestão multi-academia nesta primeira versão.
- Não reutilizar a mesma connection string, JWT signing key ou armazenamento de arquivos entre clientes.
- A hospedagem atual do GymFlow continua representando uma única academia.

## Evolução futura para SaaS multi-tenant

Antes de compartilhar uma única aplicação/banco entre academias, implementar e validar:

- entidade Academy/Tenant e resolução de tenant por domínio/subdomínio validado no servidor;
- identidade e papéis escopados por tenant, com papel de plataforma separado;
- `AcademyId` em todas as entidades de negócio e arquivos;
- filtros globais EF Core e verificações explícitas nos serviços/API;
- FKs e índices que impeçam relações entre academias;
- testes automatizados de leitura, alteração, matrícula, reserva, check-in, QR, treino, relatórios e anexos entre dois tenants;
- migração dos dados atuais para tenant inicial em cópia restaurada do banco;
- backups, exportação e exclusão de dados por tenant.

**Não habilitar multi-tenancy parcial.** A issue #48 permanece aberta até que o SaaS compartilhado seja requisito aprovado e todos os testes de isolamento estejam concluídos.
