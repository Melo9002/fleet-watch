# FleetWatch

[English](README.md) · [Guia de operação](docs/pt-BR/operacao.md) · [Guia técnico](docs/pt-BR/guia.md)

O FleetWatch ajuda a equipe de TI a descobrir **qual impressora precisa de insumo**, **onde ela fica** e **quando foi feita a última leitura**. Também monitora totens Windows, painéis e relógios. O painel e o histórico ficam no seu computador.

## Comece aqui

| O que você tem em mãos? | O que fazer |
|---|---|
| A pasta **FleetWatch-Portable** pronta | No PC Windows x64 que fará o monitoramento, copie a pasta inteira para o disco local. Dê dois cliques em **FleetWatch.cmd**. |
| O código baixado do GitHub | No Windows x64, instale o [SDK do .NET 10](https://learn.microsoft.com/pt-br/dotnet/core/install/windows) e execute **Build-Portable.cmd**. Na pasta gerada, abra **FleetWatch.cmd**. A primeira compilação usa equipamentos simulados. |
| O painel já funciona e você recebeu uma nova planilha | Vá para [Atualizar o inventário](#atualizar-o-inventário). Mantenha o banco atual. |

**Deixe a janela do servidor aberta.** Você pode fechar o navegador. A coleta continua enquanto o PC estiver ligado e sem entrar em suspensão. Para voltar ao painel, abra `FleetWatch.cmd` novamente. Como o programa escolhe uma porta local livre, um favorito salvo ontem pode apontar para um endereço antigo.

Para parar, execute **Stop-FleetWatch.cmd** na mesma pasta ou pressione **Ctrl+C** na janela do servidor. Para reiniciar, aguarde o encerramento e abra **FleetWatch.cmd** outra vez.

> **Vai trocar de PC?** Pare o programa e copie a pasta inteira para uma nova pasta local no PC de destino. Cada cópia tem seu próprio histórico. O painel portátil abre sem login e concede acesso administrativo local. Restrinja o acesso ao PC e à pasta, principalmente se ela contiver a credencial SNMP em texto simples.

## Como a leitura chega ao painel

```mermaid
flowchart TD
    A["Inventário e configuração"] --> B{"Qual é o modo?"}
    B -->|Demonstração| C["Leituras simuladas"]
    B -->|Real| D["Consultar apenas os IPs autorizados do inventário"]
    D --> P["Impressoras · ping e níveis dos insumos"]
    D --> T["Totens · ping e verificações do Windows configuradas"]
    C --> E[("Histórico de demonstração · demo.db")]
    P --> F[("Histórico real · inventory.db")]
    T --> F
    E --> G["Painel, alertas e histórico dos equipamentos"]
    F --> G
```

**A coleta e a atualização da tela têm ritmos diferentes.** Por padrão, cada módulo aguarda 60 segundos após terminar uma rodada para iniciar a próxima. Com a atualização automática ligada, o painel visível busca os resultados salvos a cada 30 segundos. O botão **Atualizar leituras** mostra os dados mais recentes do banco. Ele não consulta a impressora naquele momento.

| Dúvida | Onde olhar |
|---|---|
| Qual impressora precisa de atenção primeiro? | Clique no título da coluna de toner ou de unidade de imagem para ordenar. Clique novamente para inverter a ordem. Busque por número de série, sala, andar ou setor. |
| A impressora responde ao ping, mas o toner não aparece. É possível? | Sim. O ping verifica a comunicação pela rede. O SNMP é uma consulta separada que lê os insumos. **0%** indica uma leitura de nível vazio. Sem leitura, o nível é desconhecido. |
| A informação é recente? | Compare a última tentativa com a última leitura bem-sucedida. Se a consulta falhar, a leitura anterior permanece no histórico. Abra **Diagnóstico** para conferir os coletores. |
| O que o FleetWatch verifica nos totens? | Conforme o perfil, verifica a sessão local do Windows, os aplicativos ou navegador esperados e a fila de impressão configurada. Por padrão, relógios recebem apenas ping. |

## Atualizar o inventário

**Chegou um laboratório novo ou uma impressora mudou de sala?** Use o número de série para manter o histórico vinculado a cada impressora.

1. Em **Inventário**, exporte o CSV atual para referência. Para atualizar, prepare um CSV só de impressoras. Veja as colunas no [exemplo abaixo](#exemplo-de-csv).
2. Marque **Atualizar impressoras existentes pelo número de série**, escolha o arquivo e importe. Quando a série coincide, o programa pode atualizar o IP e a sala. Também é possível incluir impressoras novas. Confira as quantidades de inclusões, alterações e conflitos.
3. Para a coleta real, confira se cada IP novo ou alterado está em `FleetWatch.Monitoring.AllowedAddresses` no arquivo `data/local/deployment.local.json`. Reinicie após editar a configuração.
4. Busque a sala ou a série no painel. Confira o horário da leitura após a próxima coleta.

> **Remover todas as impressoras** inclui até as impressoras ocultas pela busca. Os totens e o histórico armazenado permanecem, mas os IDs removidos ficam reservados. Uma nova importação não recupera o vínculo com esse histórico. Use essa opção somente se quiser limpar o inventário de impressoras.

### Exemplo de CSV

Salve em UTF-8, com as colunas separadas por vírgulas. O primeiro campo fica vazio para o FleetWatch gerar o ID. O exemplo usa uma impressora fictícia e um IP reservado para documentação.

```csv
id,module,category,name,address,location,serial_number,room,floor,model,department
,printers,printer,Impressora do laboratório,192.0.2.42,Bloco Norte,DEMO-042,Lab 2,1,Modelo X,Laboratório
```

## Como funcionam os alertas de insumos

**Insumo baixo** considera o nível atual. Por padrão, há um alerta com **15% ou menos** e a situação é crítica com **5% ou menos**. A **possível troca antecipada** considera quanto restava *antes* de um grande aumento.

```mermaid
flowchart TD
    A{"Duas leituras comparáveis?"} -->|Não| B["Aguardar mais dados"]
    A -->|Sim| C{"Subiu pelo menos 30 pontos e chegou a 80% ou mais?"}
    C -->|Não| D["Nenhuma troca detectada"]
    C -->|Sim| E{"O nível anterior superava o limite?"}
    E -->|Sim| F["Sinalizar para análise"]
    E -->|Não| G["Dentro do limite"]
```

As leituras precisam ser consecutivas e válidas, com o mesmo insumo, índice e capacidade. Se o tempo de atividade da impressora diminuir, a comparação é interrompida. O alerta indica uma possível troca. Ele não identifica quem trocou o insumo.

**Exemplo com limite de 5%** · **5% → 95%** fica dentro do limite. **6% → 95%** gera um alerta. **6% → 25%** não caracteriza troca. O limite padrão é **15%**. Para alterá-lo, abra **Configuração → Sinalizar possível troca acima de (%)**, salve e reinicie. Confira os eventos em **Logs de Troca**.

## Se algo der errado

| Sintoma | Primeira verificação |
|---|---|
| O navegador não abriu | No mesmo PC, abra o endereço mostrado na janela do servidor. |
| Só aparecem equipamentos de exemplo | A primeira compilação usa o modo de demonstração. A coleta real exige `DemoMode=false`, `Monitoring.EnableLiveCollection=true`, IPs autorizados e inventário real. [Guia de configuração](docs/pt-BR/operacao.md#configuração-inventário-e-acesso). |
| A impressora aparece sem os níveis dos insumos | Confira o IP e a lista de endereços autorizados. Verifique se a impressora aceita SNMPv2c e se a comunidade de leitura está configurada. Veja [credenciais da versão portátil](docs/pt-BR/operacao.md#transferir-o-painel-local-windows-x64). |
| Apareceu `FW-LOCK` | Outro processo está usando o banco. Encerre a cópia anterior no PC em que ela está rodando. Confira também se algum serviço usa esse banco. Nunca apague o banco ou os arquivos de bloqueio para forçar a abertura. |
| A coleta precisa voltar após reiniciar o PC | A versão portátil depende da sessão do Windows. Veja a [instalação como serviço do Windows](docs/pt-BR/operacao.md#instalação-e-ciclo-de-vida-no-windows). |

## Rodar a demonstração pelo código-fonte

Com o Git e o SDK do .NET 10 instalados, execute os comandos na raiz do repositório. O arquivo [global.json](global.json) define a versão do SDK.

```powershell
dotnet restore FleetWatch.slnx --locked-mode
dotnet run --project src/FleetWatch.Web --no-restore -- --urls http://localhost:5078
```

Abra [localhost:5078](http://localhost:5078). A demonstração padrão usa um banco SQLite separado e não consulta equipamentos reais. Experimente ordenar a lista de impressoras e abrir **PRN-DEMO-D** para analisar uma possível troca.

## Guias do projeto

- [Escopo, arquitetura, configuração, desenvolvimento e solução de problemas](docs/pt-BR/guia.md)
- [Demonstração, módulos, acesso e instalação no Windows](docs/pt-BR/operacao.md)
- [Evidências da campanha MVP](docs/pt-BR/campanha.md)
- [Decisões da fundação](docs/pt-BR/adr/0001-fundacao.md) · [Decisões de monitoramento](docs/pt-BR/adr/0002-monitoramento.md)
- [Roteiro](docs/pt-BR/roteiro.md) · [Histórico de mudanças](CHANGELOG.md#português-brasil)
- [Como contribuir](CONTRIBUTING.md#português-brasil) · [Segurança e privacidade](SECURITY.md#português-brasil) · [Instruções para agentes](AGENTS.md#português-brasil)

O FleetWatch está disponível sob a [Licença MIT](LICENSE). As dependências de terceiros mantêm suas próprias licenças.
