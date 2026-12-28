# Publicação segura do GymFlow na MonsterASP / RunASP

Este procedimento acompanha o pacote produzido pelo workflow **MVC MonsterASP publish package**. O workflow apenas gera arquivos; ele não publica automaticamente nem executa comandos no banco de produção.

## Arquivos do artefato

- `GymFlow-MVC-MonsterASP.zip`: aplicação MVC + API compilada em Release.
- `GymFlow-Migrations-Idempotent.sql`: script EF Core idempotente com as migrations do projeto.
- `2026-12-04-categorias-aulas-ptbr.sql`: aumenta com segurança o limite da categoria e insere as modalidades oficiais sem duplicar.
- `Verificar-Migracoes-GymFlow.sql`: consulta somente leitura que compara o histórico do banco com as oito migrations esperadas.
- Este guia.

## Antes de tocar na produção

1. Revise a minuta em `GymManagementPL/Views/Home/Privacy.cshtml`: substitua todos os nomes e contatos fictícios pelos dados verdadeiros do controlador (razão social/nome, CNPJ/CPF, endereço e canal de privacidade). Confirme finalidades, bases legais para dados comuns e sensíveis, prazos de retenção, operadores e eventual transferência internacional com o responsável pela academia. Não publique a minuta fictícia como política vigente.
2. Confirme que o canal de privacidade informado realmente é monitorado e que existe um processo para atender solicitações dos titulares.
3. Confirme que o artefato foi gerado a partir do commit que será publicado.
4. Ative uma janela de manutenção e impeça novos cadastros/renovações durante a atualização.
5. Faça backup completo do banco `db80215` e confirme que o backup pode ser restaurado.
6. Exporte/registre a contagem de linhas de `Memberships`, `Categories` e `__EFMigrationsHistory`.
7. Execute `Verificar-Migracoes-GymFlow.sql` no banco de produção em modo somente leitura. Ele lista as oito migrations esperadas, as pendentes, migrations desconhecidas e o total. A última contagem informada anteriormente foi de cinco registros no histórico; como o código atual espera oito, confirme se as três migrations mais recentes já foram aplicadas. Não presuma que o banco está atualizado.
8. Compare cada migration aplicada com a sequência esperada no repositório:
   - `20251014085127_InitialCreate`
   - `20251111071634_ModifyPhotoColumnInMemberTable`
   - `20251112084805_AddIdentityTables`
   - `20260713182808_FixPhoneConstraint`
   - `20261117180000_AddStudentWorkouts`
   - `20261119190000_AllowMembershipRenewals`
   - `20261207180000_IncreaseCategoryNameLength`
   - `20261207193000_AddGymPhysicalAccess`

   Se houver migration pendente, desconhecida ou aplicada manualmente sem registro, PARE. Faça backup restaurável, homologue a atualização em uma cópia e só então execute o SQL idempotente. Não publique o novo código antes de o banco estar no schema esperado.

## Ordem da atualização

1. Em uma cópia restaurada de homologação, execute `Verificar-Migracoes-GymFlow.sql` para identificar migrations pendentes ou desconhecidas.
2. Se houver pendências conhecidas, execute `GymFlow-Migrations-Idempotent.sql` somente nessa cópia restaurada e valide a preservação dos dados. Se houver migration desconhecida, pare e investigue; não tente removê-la.
3. Execute novamente `Verificar-Migracoes-GymFlow.sql` e confirme que as oito migrations esperadas estão aplicadas e nenhuma migration desconhecida aparece.
4. Compare contagens e dados antigos, principalmente matrículas vencidas/renovadas, categorias, treinos e registros de acesso.
4. Ainda em homologação, execute `2026-12-04-categorias-aulas-ptbr.sql`. Ele usa transação e não remove categorias existentes.
5. Teste login MVC, cadastro de aluno, criação/consulta de matrícula, renovação do mesmo plano, categorias e aulas.
6. Só depois de homologar e confirmar backup restaurável, repita a sequência no banco de produção durante a janela de manutenção.
7. Publique o conteúdo de `GymFlow-MVC-MonsterASP.zip` no diretório da aplicação e reinicie o site pelo painel da hospedagem.
8. Mantenha `Database__ApplyMigrations=false`. Não habilite migrations automáticas em produção.
9. No GitHub, execute manualmente o workflow **MonsterASP read-only smoke test** depois de publicar a versão correspondente. O health check deve informar `revision: 20261228-release-9`; o smoke também alerta se `/Home/Privacy` ainda não estiver disponível. Ele não altera dados e confirma as páginas públicas e o bloqueio das rotas privadas sem token. **O marcador identifica apenas a versão do código: não comprova que as migrations foram aplicadas.** A validação do schema continua obrigatória pelo script SQL somente leitura e pela comparação das oito migrations esperadas, antes de qualquer publicação que dependa delas.
10. Faça os testes pós-publicação abaixo antes de reabrir o sistema.

**Não execute os dois scripts às cegas.** O script EF é idempotente em relação ao histórico EF, mas isso não corrige um banco cujo histórico foi alterado manualmente ou que recebeu mudanças fora das migrations. A idempotência também não substitui backup nem homologação.

## Configuração persistente de Data Protection

A MonsterASP documenta que o armazenamento padrão de Data Protection pode ser efêmero na hospedagem compartilhada. Por isso, em Production o GymFlow usa automaticamente `Path.Combine(ContentRootPath, "..", "private", "keys")`, que o provedor mapeia para a pasta privada ao lado de `wwwroot`. A pasta fica fora da raiz pública e não é substituída pelo WebDeploy.

O caminho pode ser sobrescrito por `DataProtection__KeysDirectory`, desde que seja absoluto, privado e persistente. O startup rejeita qualquer diretório dentro de `wwwroot` ou `ContentRootPath`, testa a permissão de escrita e grava um marcador protegido persistente. Em reciclagens futuras, precisa conseguir descriptografar esse marcador com as chaves anteriores; se o key ring sumir, a aplicação falha em vez de invalidar cookies silenciosamente. `/api/health` confirma que existem arquivos de chave e o marcador privado. `/api/health` confirma `dataProtectionKeysPersisted: true` somente quando a pasta privada contém ao menos uma chave. **Não use DPAPI** nesse host: a documentação da MonsterASP orienta armazenar o key ring diretamente na pasta privada, sem `ProtectKeysWithDpapi` ou `ProtectKeysWithDpapiNG`. O provedor informa que a pasta privada é isolada por site; as chaves XML ficam sem criptografia em repouso, portanto nunca copie essa pasta para `wwwroot`, Git ou artefatos públicos.

A troca do repositório de chaves pode invalidar cookies e tokens antiforgery antigos; após a primeira publicação, entre novamente em uma sessão limpa. Inclua `private/keys` (inclusive `.gymflow-data-protection-probe`) no backup privado do site, com acesso restrito; esses XML não são criptografados em repouso pelo host. O teste de integração cria uma chave, reinicializa um provider independente e confirma que ele consegue descriptografar o conteúdo. Em implantação com várias instâncias, todas precisam compartilhar o mesmo key ring e o mesmo nome de aplicação.

Mantenha também:
- `ASPNETCORE_ENVIRONMENT=Production`
- `Database__ApplyMigrations=false`
- `Jwt__Key` configurada como segredo forte, nunca dentro do repositório
- connection string configurada no painel, nunca no arquivo público do projeto

## Testes pós-publicação

- `GET /api/health` deve responder HTTP 200 e `status: ok`.
- `/Account/Login` deve carregar em HTTPS.
- Rotas privadas da API sem token devem responder HTTP 401.
- Entrar no MVC com uma conta de teste autorizada.
- Cadastrar um aluno de homologação e confirmar que permanece após atualizar a página.
- Criar/consultar uma matrícula e verificar o histórico de renovação.
- Criar uma aula e validar reserva/cancelamento.
- Conferir as permissões de cada perfil sem usar contas reais de alunos para testes destrutivos.
- Validar o QR de entrada com matrícula vigente, QR expirado, QR já utilizado e matrícula vencida; confirmar que cada tentativa fica no histórico.

Se qualquer etapa falhar, mantenha a manutenção ativa, consulte os logs e restaure o backup somente com um plano de recuperação validado. Não tente corrigir falha de schema habilitando migrations automáticas no site.

## Limites conhecidos da versão

O QR de presença em aulas coletivas é um recurso separado do controle de entrada física na academia. O endpoint `POST /api/checkin` ainda não libera acesso e permanece desativado com HTTP 501; não use esse endpoint como controle de catraca. O controle de entrada por QR Code está integrado à branch `main` dos repositórios MVC/API e Mobile: o aluno solicita um QR de uso único com validade de 90 segundos no app, e a recepção valida pela tela `/AccessCheckIn`. Antes de ativá-lo, aplique a migration `20261207193000_AddGymPhysicalAccess` em homologação e depois produção, teste câmera no navegador escolhido e publique a versão mobile correspondente. Não existe integração com catraca física nesta etapa.
