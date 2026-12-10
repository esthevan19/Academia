# Revisão de produção: GymFlow / MonsterASP

> Atualizado em 09/12/2026 após o hardening de uploads, cookies, cabeçalhos HTTP, política de privacidade e edição de treinos.

## Evidências do log fornecido em 20/11/2026

- A aplicação inicia em modo `Production` e responde a consultas reais SQL/Identity.
- O log histórico compartilhado apresentou aviso de chave efêmera no ambiente em que foi coletado. Isso não comprova que o ambiente Production sob IIS use armazenamento efêmero; o ASP.NET Core detecta IIS e usa o Registro HKLM com ACL e DPAPI.
- **Não há uma exceção do GET /Member/Create** no trecho compartilhado. Não é possível atribuir o HTTP 500 apenas a essas mensagens.
- Alterações neste documento não são uma migração do banco: mantenha `Database__ApplyMigrations=false`.

## Chaves persistentes para cookies e antiforgery

A aplicação mantém a autodetecção padrão do ASP.NET Core e define `SetApplicationName("GymFlow")`. **Quando hospedada no IIS, o ASP.NET Core persiste as chaves no Registro HKLM**, em uma chave ACL restrita à identidade do processo do site, e as protege com DPAPI. Portanto, não é necessário inventar ou configurar um caminho de pasta manual na MonsterASP quando o aplicativo está hospedado pelo IIS.

A variável opcional `DataProtection__KeysDirectory` só deve ser usada se o provedor indicar outro repositório persistente. Nesse caso, o caminho precisa ser absoluto, privado, fora de `wwwroot` e da pasta substituída pelo WebDeploy, com leitura/escrita apenas para a identidade do site. O código protege as chaves com DPAPI no Windows. Em web farm, todas as instâncias precisam compartilhar o mesmo key ring e a mesma configuração de proteção.

O aviso antigo de "sem pasta persistente explícita" foi removido: ele era enganoso porque ignorava o armazenamento automático no IIS. A evidência definitiva do ambiente hospedado deve vir da configuração IIS/provedor e de testes de cookie após reciclagem do AppPool, não da ausência de uma variável de caminho.

**Nunca publique chaves XML, senhas SQL, tokens ou capturas do armazenamento de chaves.**

## Mapeamento de objetos

A dependência AutoMapper 15.1.4 foi removida do projeto e substituída por Mapster 7.4.0 e posteriormente atualizada para 10.0.14, distribuído sob licença MIT. Os mapeamentos utilizados pelos serviços foram migrados para configuração explícita em `MappingProfiles`, compilada durante a inicialização. Não é necessária chave comercial nem variável secreta para o mecanismo de mapeamento.

A migração inicial passou na CI da PR #60 e a atualização para Mapster 10.0.14 passou na PR #73: build Release, contratos de segurança, cadastro MVC autenticado, teste SQL Server e verificação `dotnet ef migrations has-pending-model-changes`. Não são necessárias chaves/licenças para o mapeamento.

## Publicação

1. Faça backup verificado do SQL Server antes de publicar.
2. Confirme `ASPNETCORE_ENVIRONMENT=Production`, `ConnectionStrings__DefaultConnection`, `Jwt__Key`, `Database__ApplyMigrations=false`.
3. Atualize o branch `main` no seu computador e publique `GymManagementPL` com o perfil WebDeploy existente.
4. Se a publicação for feita pelo ZIP de artefato GitHub Actions, extraia o pacote **interno** para a pasta da aplicação: não envie o ZIP de artefato bruto ao servidor sem extração.
5. Abra `https://gymflowfit.runasp.net/api/health`. Na versão nova deve responder HTTP 200 com `status: ok` e `revision: 20261209-release-4`. HTTP 404 significa que a versão nova pode não estar publicada; HTTP 503 indica falha de conexão ao banco (não compartilhe a string SQL).
6. Se o HTTP 500 persistir, use o **código de referência** exibido na página atualizada e verifique o log de erro correspondente. Envie só a exceção sem credenciais nem dados de alunos.
7. Faça login SuperAdmin, abra Alunos > Cadastrar aluno, faça um teste autorizado, retorne à listagem e verifique a persistência. Só então teste os demais perfis e o APK.

## Estado dos testes

A suíte `MVC authenticated member create integration` abre e posta um formulário real com antiforgery e persiste em SQL descartável, além de validar o GET e acesso autorizado/negado das páginas dos seis perfis. Os testes em CI **não executam gravação na MonsterASP** nem cobrem um Android físico.

A migração de renovação de matrícula e as migrações subsequentes passaram no teste de integração SQL Server efêmero. A CI também executa `dotnet ef migrations has-pending-model-changes`, sem ignorar o alerta, e confirmou que o modelo corresponde ao snapshot. O histórico de produção foi visto anteriormente com cinco registros, enquanto o código atual contém oito migrations; executar `scripts/Verificar-Migracoes-GymFlow.sql` para confirmar as três últimas antes da publicação. Isso **não substitui** o teste em uma cópia restaurada do banco hospedado. Mantenha `Database__ApplyMigrations=false` em produção até existir backup restaurável e homologação em staging.
