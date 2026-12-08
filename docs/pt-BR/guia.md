# Guia de desenvolvimento e configuração do FleetWatch

[English](../en/guide.md)

## Visão e escopo

O FleetWatch ajuda a TI a encontrar equipamentos que precisam de atenção e entender por que uma leitura está atual, desatualizada ou indisponível. Os dois módulos compartilham inventário, intervalos de coleta, armazenamento e convenções do painel.

- Impressoras terão alcance e latência, níveis de insumo via SNMP, limites configuráveis, histórico, suspeitas de troca e busca, ordenação, filtros e exportação do inventário.
- Totens terão alcance e latência, sessões do Windows, verificação configurável de processos, filas de impressão e histórico. Um relógio pode ter só a checagem de alcance. A manutenção terá autorização separada da coleta de leitura.
- O Marco 00 executa exemplos sintéticos e estabelece os contratos. Nenhum coletor real ou controle de manutenção está disponível.

## Estrutura

| Diretório | Responsabilidade |
|---|---|
| src/FleetWatch.Core | Tipos compartilhados de observação, tentativa, evento, coletor e inventário. Dados específicos de impressoras e totens em módulos separados. Sem dependências de web, armazenamento ou protocolo. |
| src/FleetWatch.Storage | Inicialização e consulta do inventário SQLite com parâmetros. Sem chamadas de rede ou interface. |
| src/FleetWatch.Web | Inicialização, configuração, localização, identidade visual, cenários sintéticos e Razor Pages. |
| tests/FleetWatch.Tests | Testes xUnit de comportamento e integração HTTP em memória e SQLite. |
| config, docs | Configuração de exemplo e documentação bilíngue. |

O painel lê o inventário no SQLite e reconstrói as observações da demonstração com o arquivo de exemplos. A idade das leituras parte da inicialização do processo, então a tela mostra dados desatualizados depois do limite. A última observação válida e a tentativa mais recente têm horários próprios. Uma falha mantém a leitura anterior e não altera a condição do equipamento. A disponibilidade do coletor é independente do estado do dispositivo. A certeza de um evento é diferente da sua gravidade. Histórico persistente de telemetria, consultas e revisão de eventos estão planejados.

## Desenvolvimento e QA

Instale Git e um SDK .NET 10 compatível. Na raiz do checkout, execute:

    dotnet restore FleetWatch.slnx --locked-mode
    dotnet build FleetWatch.slnx --configuration Release --no-restore
    dotnet test FleetWatch.slnx --configuration Release --no-build
    dotnet format FleetWatch.slnx --verify-no-changes --no-restore
    dotnet run --project src/FleetWatch.Web --no-restore -- --urls http://localhost:5078

Abra o endereço local, confira os dois módulos e a troca de idioma, e pressione Ctrl+C para encerrar. Os testes usam pastas temporárias e um servidor de teste em memória. Nenhum equipamento é consultado. A CI roda em Windows e Linux. Avisos do compilador e do NuGet fazem a compilação falhar. Atualize as versões em Directory.Packages.props e regenere e revise os arquivos de lock juntos.

## Referência de configuração

Copie [o exemplo](../../config/appsettings.example.json) para uma pasta externa de implantação. Defina FLEETWATCH_CONFIG com o caminho absoluto do arquivo ou omita a variável para usar os padrões. Um arquivo definido explicitamente que não existe ou tem JSON inválido impede a inicialização. Variáveis como FleetWatch__DemoMode sobrescrevem o JSON. Argumentos da linha de comando têm prioridade sobre essas variáveis. Reinicie a aplicação após editar a configuração.

| Chave em FleetWatch | Padrão | Comportamento |
|---|---|---|
| DemoMode | true | Carrega só o inventário sintético em demo.db. False abre inventory.db separado e inicialmente vazio. |
| DataDirectory | pasta FleetWatch dentro dos dados locais da conta | Diretório absoluto com permissão de escrita para a aplicação. Mantenha fora do checkout e de compartilhamentos de rede. |
| StaleAfterSeconds | 180 | De 30 a 86.400 segundos. A idade é contada a partir da última leitura válida. |
| Branding:OrganizationName | FleetWatch | Nome de exibição opcional em texto, com até 80 caracteres. |
| Branding:LogoPath | sem logo personalizado | Caminho absoluto opcional de PNG local com até 1 MiB e 2.048 pixels por lado. Se o arquivo faltar, não puder ser lido ou falhar nas verificações de formato, o painel volta à marca em texto. |
| Branding:AccentColor | #2563eb | Cor opcional em hexadecimal com seis dígitos e # no início. Cores inválidas usam o padrão. |

A interface aceita en e pt-BR. O inglês é usado quando não há um idioma compatível. O cabeçalho permite escolher o idioma. As datas usam o formato local e são exibidas em UTC. A demonstração web usa HTTP restrito à máquina para desenvolvimento. Não a exponha como serviço de produção enquanto faltarem autenticação e controles de implantação.

## Solução de problemas

- SDK incompatível: execute dotnet --list-sdks e compare a faixa com global.json.
- Falha na inicialização: verifique caminhos absolutos, limites numéricos e permissões de escrita na pasta de dados.
- Painel vazio: confira DemoMode. Desativar a demonstração não habilita coleta real.
- Dados antigos na demonstração: reiniciar redefine os horários de exemplo. O inventário sintético continua em demo.db. Para um teste limpo, use uma pasta temporária em DataDirectory.
