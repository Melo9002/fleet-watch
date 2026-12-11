# Guia de desenvolvimento e configuração do FleetWatch

[English](../en/guide.md)

## Visão e escopo

O FleetWatch ajuda a TI a encontrar equipamentos que precisam de atenção e entender por que uma leitura está atual, desatualizada ou indisponível. Os dois módulos compartilham inventário, intervalos de coleta, armazenamento e convenções do painel.

- Impressoras têm alcance e latência, insumos via SNMP, limites configuráveis, histórico, suspeitas de troca e busca, ordenação, filtros e exportação.
- Totens têm alcance e latência, sessões de console Windows, verificação configurável de processos, filas e histórico. Relógios podem ter apenas checagem de alcance. A manutenção tem autorização própria.
- A demonstração padrão não consulta equipamentos reais. Veja o [guia de operação](operacao.md) para configuração real explícita e limites de validação.

## Estrutura

| Diretório | Responsabilidade |
|---|---|
| src/FleetWatch.Core | Tipos compartilhados de observação, tentativa, evento, coletor e inventário. Dados específicos de impressoras e totens em módulos separados. Sem dependências de web, armazenamento ou protocolo. |
| src/FleetWatch.Storage | Inventário, tentativas, observações, alertas, eventos, migrações e resumos de coleta em SQLite parametrizado. Sem rede ou interface. |
| src/FleetWatch.Web | Coletas independentes, adaptadores de protocolo, cenários sintéticos, acesso, configuração e Razor Pages. |
| tests/FleetWatch.Tests | Testes xUnit de comportamento e integração HTTP em memória e SQLite. |
| config, docs | Configuração de exemplo e documentação bilíngue. |

A demonstração cria cenários no mesmo banco SQLite e fluxo usados pelos coletores reais. Reiniciar preserva o histórico existente. A última tentativa e a última leitura válida têm horários próprios. Uma consulta com erro não substitui uma observação válida. A disponibilidade do coletor independe da condição do equipamento. A certeza de um evento é diferente da gravidade.

## Desenvolvimento e QA

Instale Git e um SDK .NET 10 compatível. Na raiz do checkout, execute:

    dotnet restore FleetWatch.slnx --locked-mode
    dotnet build FleetWatch.slnx --configuration Release --no-restore
    dotnet test FleetWatch.slnx --configuration Release --no-build
    dotnet format FleetWatch.slnx --verify-no-changes --no-restore
    dotnet run --project src/FleetWatch.Web --no-restore -- --urls http://localhost:5078

Abra o endereço local, confira os dois módulos e a troca de idioma, e pressione Ctrl+C para encerrar. Os testes usam pastas temporárias e um servidor de teste em memória. Nenhum equipamento é consultado. A CI roda em Windows e Linux. Avisos do compilador e do NuGet fazem a compilação falhar. Atualize as versões em Directory.Packages.props e regenere e revise os arquivos de lock juntos.

## Referência de configuração

Copie [o exemplo](../../config/appsettings.example.json) para uma pasta externa. Defina FLEETWATCH_CONFIG com o caminho absoluto ou use --deployment-config. Um arquivo explícito ausente ou inválido impede a inicialização. Variáveis como FleetWatch__DemoMode sobrescrevem o JSON. Argumentos têm prioridade. Reinicie após uma alteração. A página de configuração, disponível a administradores, edita apenas campos numéricos permitidos no arquivo externo.

| Chave em FleetWatch | Padrão | Comportamento |
|---|---|---|
| DemoMode | true | Carrega só o inventário sintético em demo.db. False abre inventory.db separado e inicialmente vazio. |
| DataDirectory | pasta FleetWatch dentro dos dados locais da conta | Diretório absoluto com permissão de escrita para a aplicação. Mantenha fora do checkout e de compartilhamentos de rede. |
| StaleAfterSeconds | 180 | De 30 a 86.400 segundos. A idade é contada a partir da última leitura válida. |
| Branding:OrganizationName | FleetWatch | Nome de exibição opcional em texto, com até 80 caracteres. |
| Branding:LogoPath | sem logo personalizado | Caminho absoluto opcional de PNG local com até 1 MiB e 2.048 pixels por lado. Se o arquivo faltar, não puder ser lido ou falhar nas verificações de formato, o painel volta à marca em texto. |
| Branding:AccentColor | #2563eb | Cor opcional em hexadecimal com seis dígitos e # no início. Cores inválidas usam o padrão. |

A interface aceita en e pt-BR, guarda a escolha em um cookie e usa inglês quando não há idioma compatível. As datas usam o formato local e aparecem em UTC. Use loopback para desenvolvimento. Acesso remoto de operadores exige HTTPS e a função correspondente.

## Solução de problemas

- SDK incompatível: execute dotnet --list-sdks e compare a faixa com global.json.
- Falha na inicialização: verifique caminhos absolutos, limites numéricos e permissões de escrita na pasta de dados.
- Painel vazio: confira DemoMode, o inventário e os filtros. Desativar a demonstração não habilita a coleta real.
- Dados antigos na demonstração: os cenários desatualizados permanecem assim de propósito. Para reiniciar a demonstração, use outra pasta de dados.
