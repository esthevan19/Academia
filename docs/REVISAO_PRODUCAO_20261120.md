# Revisão de produção: GymFlow / MonsterASP

> Atualizado em 10/12/2026 após o hardening de uploads, cookies, cabeçalhos HTTP, política de privacidade e edição de treinos.

## Evidências do log fornecido em 20/11/2026

- A aplicação inicia em modo `Production` e responde a consultas reais SQL/Identity.
- O log histórico apresentou aviso de chave efêmera. A documentação específica da MonsterASP informa que o armazenamento padrão pode ser efêmero na hospedagem compartilhada; não assumir que o comportamento genérico do IIS (HKLM/DPAPI) se aplica ao plano. A implementação atual usa a pasta privada persistente do provedor e valida um marcador protegido em cada inicialização.
- **Não há uma exceção do GET /Member/Create** no trecho compartilhado. Não é possível atribuir o HTTP 500 apenas a essas mensagens.
- Alterações neste documento não são uma migração do banco: mantenha `Database__ApplyMigrations=false`.

## Chaves persistentes para cookies e antiforgery

A documentação específica da MonsterASP (atualizada em 02/11/2026) informa que o armazenamento padrão de Data Protection pode ser efêmero na hospedagem compartilhada. O GymFlow agora configura automaticamente `Path.Combine(ContentRootPath, "..", "private", "keys")` em Production, conforme o caminho privado recomendado pelo provedor. Esse diretório fica fora de `wwwroot` e sobrevive a publicações.

`DataProtection__KeysDirectory` permanece como override opcional para outro diretório absoluto e privado. O startup testa a permissão de escrita e interrompe a inicialização se o AppPool não puder gravar. **Não aplicamos DPAPI** no MonsterASP, seguindo a orientação do provedor: o key ring XML fica na pasta privada isolada do site, sem criptografia em repouso. Nunca publicar esses arquivos ou colocá-los em `wwwroot`.

O startup rejeita diretórios dentro de `wwwroot` ou `ContentRootPath`, cria/abre o key ring e valida um marcador protegido persistente antes de aceitar tráfego. Se as chaves anteriores desaparecerem, a aplicação não inicia com um key ring novo e não invalida cookies silenciosamente. `/api/health` reporta `dataProtectionKeysPersisted: true` sem revelar caminho ou conteúdo. O teste de integração também abre um provider independente com o mesmo diretório e confirma leitura após reinicialização simulada. Após a primeira publicação com o novo repositório, os usuários podem precisar entrar novamente porque cookies antigos foram protegidos com outro key ring. O backup privado deve preservar a pasta `private/keys` e o marcador `.gymflow-data-protection-probe`; restrinja o acesso aos backups porque os XML do key ring ficam sem criptografia em repouso pelo host.

**Nunca publique chaves XML, senhas SQL, tokens ou capturas do armazenamento de chaves.**

## Mapeamento de objetos

A dependência AutoMapper 15.1.4 foi removida do projeto e substituída por Mapster 7.4.0 e posteriormente atualizada para 10.0.14, distribuído sob licença MIT. Os mapeamentos utilizados pelos serviços foram migrados para configuração explícita em `MappingProfiles`, compilada durante a inicialização. Não é necessária chave comercial nem variável secreta para o mecanismo de mapeamento.

A migração inicial passou na CI da PR #60 e a atualização para Mapster 10.0.14 passou na PR #73: build Release, contratos de segurança, cadastro MVC autenticado, teste SQL Server e verificação `dotnet ef migrations has-pending-model-changes`. Não são necessárias chaves/licenças para o mapeamento.

## Publicação

1. Faça backup verificado do SQL Server antes de publicar.
2. Confirme `ASPNETCORE_ENVIRONMENT=Production`, `ConnectionStrings__DefaultConnection`, `Jwt__Key`, `Database__ApplyMigrations=false`.
3. Atualize o branch `main` no seu computador e publique `GymManagementPL` com o perfil WebDeploy existente.
4. Se a publicação for feita pelo ZIP de artefato GitHub Actions, extraia o pacote **interno** para a pasta da aplicação: não envie o ZIP de artefato bruto ao servidor sem extração.
5. Abra `https://gymflowfit.runasp.net/api/health`. Na versão nova deve responder HTTP 200 com `status: ok` e `revision: 20261210-release-8`. HTTP 404 significa que a versão nova pode não estar publicada; HTTP 503 indica falha de conexão ao banco (não compartilhe a string SQL).
6. Se o HTTP 500 persistir, use o **código de referência** exibido na página atualizada e verifique o log de erro correspondente. Envie só a exceção sem credenciais nem dados de alunos.
7. Faça login SuperAdmin, abra Alunos > Cadastrar aluno, faça um teste autorizado, retorne à listagem e verifique a persistência. Só então teste os demais perfis e o APK.

## Estado dos testes

A suíte `MVC authenticated member create integration` abre e posta um formulário real com antiforgery e persiste em SQL descartável, além de validar o GET e acesso autorizado/negado das páginas dos seis perfis. Os testes em CI **não executam gravação na MonsterASP** nem cobrem um Android físico.

A migração de renovação de matrícula e as migrações subsequentes passaram no teste de integração SQL Server efêmero. A CI também executa `dotnet ef migrations has-pending-model-changes`, sem ignorar o alerta, e confirmou que o modelo corresponde ao snapshot. O histórico de produção foi visto anteriormente com cinco registros, enquanto o código atual contém oito migrations; executar `scripts/Verificar-Migracoes-GymFlow.sql` para confirmar as três últimas antes da publicação. Isso **não substitui** o teste em uma cópia restaurada do banco hospedado.

O cancelamento de matrícula é uma operação de encerramento de vigência, não exclusão física: é serializado no SQL Server, atualiza `EndDate`/`UpdatedAt` e preserva a linha para auditoria. A tela separa matrículas canceladas de vencidas no resumo e no indicador visual; o teste MVC autenticado confirma a persistência e a apresentação do status `Cancelada`. Mantenha `Database__ApplyMigrations=false` em produção até existir backup restaurável e homologação em staging.
