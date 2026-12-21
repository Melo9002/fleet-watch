# Operação do FleetWatch

[English](../en/operations.md)

## Demonstração e uso diário

Inicie o FleetWatch com a configuração padrão do [início rápido](../../README.pt-BR.md). A demonstração usa um banco SQLite próprio e não consulta equipamentos reais. A tela inicial mostra leituras atuais, desatualizadas e desconhecidas para impressoras e totens. Veja **PRN-DEMO-C** para toner crítico, **PRN-DEMO-D** para possível troca e leituras históricas, **TOTEM-DEMO-C** para sessão ausente e **PANEL-DEMO-A** para inspeção negada com resposta de rede. O Diagnóstico mostra o resultado de cada coletor e a falha inicial simulada do coletor de totens, substituída por uma coleta sintética posterior.

Busque por IP, número de série, sala, andar, modelo ou setor. Clique no cabeçalho de uma coluna de impressoras para ordenar e clique novamente para inverter. Use as opções de coluna para escolher o que exibir. A exportação CSV inclui os campos de identificação mesmo quando ocultos na tela. Atualizar leituras carrega os dados mais recentes sem alterar a ordenação nem as colunas. Logs de Troca lista as possíveis trocas detectadas pelo FleetWatch, com os níveis anterior e atual quando disponíveis e o resultado da auditoria conforme o limite configurado.

Para capturas da documentação, use uma pasta de dados sintética nova. Capture a tela inicial, a lista de impressoras filtrada e a ficha do equipamento nos dois idiomas. Evite mostrar inventário real, credenciais ou configuração privada.

No Windows, publique a versão local com `dotnet publish src/FleetWatch.Web -c Release -o data/local/app` e salve a configuração privada em `data/local/deployment.local.json`. Abra `FleetWatch.cmd` para iniciar, parar, abrir o painel ou ver o status. O painel fica em `http://127.0.0.1:5078`. A opção Manter PC acordado suspende temporariamente o repouso automático até o FleetWatch parar. O aplicativo roda na sua sessão do Windows. Para iniciar automaticamente depois de reiniciar o computador, use a instalação como serviço do Windows.

Em outro computador ou outra conta do Windows, use a opção 8 do `FleetWatch.cmd` para cadastrar a comunidade SNMP de leitura. O Windows protege essa credencial para a conta que a salvou. Em `FleetWatch:DataDirectory`, no JSON de implantação, informe o caminho absoluto da pasta de inventário e histórico no novo computador e inicie o FleetWatch.

O iniciador do Windows abre o painel sem pedir login. Esse modo aceita acessos apenas por localhost e inclui inventário e configurações. Use uma implantação autenticada para acessar de outros computadores ou executar ações de manutenção.

O iniciador usa a variável de ambiente `FLEETWATCH_SNMP_COMMUNITY` quando configurada, ou a comunidade salva para a conta atual do Windows. Sem esses dados, ele orienta a consultar a configuração `Community` do monitor antigo ou o suporte de impressoras. Salve a comunidade de leitura pela opção 8 e reinicie o FleetWatch. Com o monitoramento ativo, é possível verificar o alcance das impressoras antes de configurar as leituras de insumos.

Para transferir a comunidade SNMP salva, use a opção 9 nos dois computadores. O FleetWatch cria automaticamente a pasta `data/local/snmp-transfer`, ignorada pelo Git. Crie uma solicitação no PC novo e copie `fleetwatch-snmp-request.cer` para a mesma pasta no PC antigo. Compare os códigos exibidos e confirme a exportação. Copie `fleetwatch-snmp-transfer.cms` de volta para o PC novo e importe em até um dia. O Windows armazena a credencial localmente e remove a chave de transferência após a importação.

## Impressoras

O coletor usa ICMP separadamente de consultas limitadas SNMPv2c Get/GetNext à Printer-MIB pública. Identifica preto, ciano, magenta, amarelo e Unidade de Imagem quando o equipamento os expõe. Um 0% medido é diferente de um insumo sem leitura, sem suporte ou indisponível. MIBs proprietárias e SNMPv3 ficam fora desta versão. Avalie suporte e requisitos de transporte antes de habilitar v2c na rede.

Os limites são inclusivos. Os padrões são 15% para alerta e 5% para crítico. Um salto de pelo menos 30 pontos percentuais para 80% ou mais, partindo de um nível acima do limite de troca antecipada, pode gerar uma suspeita. A regra exige observações válidas consecutivas, mesmo índice de insumo e capacidade e tempo de atividade sem reset. Uma falha de comunicação, leitura ausente ou reset interrompe a comparação. A possível troca não identifica quem trocou o insumo.

Referência: [RFC 3805 Printer-MIB](https://www.rfc-editor.org/rfc/rfc3805.html).

## Totens, painéis e relógios

O coletor Windows checa alcance, presença de sessão de console, processos esperados e o nome exato de uma fila de impressão, conforme o perfil da categoria. Um dos processos da lista é suficiente. Por padrão, totens verificam sessão de console e navegador, painéis verificam navegador e relógios verificam só alcance. Um perfil configurado substitui o padrão daquela categoria. A fila de impressão só é checada quando configurada.

A inspeção remota usa CIM sobre DCOM com a identidade do serviço. Valide as permissões dessa conta para as consultas autorizadas em equipamentos de teste. A consulta não enumera sessões RDP e não armazena nomes de usuários. O ping demonstra resposta de rede. O processo aberto e a fila Windows são sinais diferentes da disponibilidade do aplicativo e da impressão física. Erro, acesso negado, tempo limite, ausência e não aplicável são resultados distintos.

Referência: [Acesso remoto WMI no Windows](https://learn.microsoft.com/windows/win32/wmisdk/securing-a-remote-wmi-connection).

## Configuração, inventário e acesso

Copie [o exemplo completo](../../config/appsettings.example.json) para uma pasta externa com acesso controlado. Use --deployment-config com o caminho absoluto ou defina FLEETWATCH_CONFIG. Argumentos têm prioridade sobre variáveis de ambiente, que têm prioridade sobre o JSON. Administradores podem editar na página de configuração os limites de intervalo, tempo limite, concorrência, retenção, atualização e insumos. Reinicie para aplicar. A revisão do arquivo impede sobrescrever edições concorrentes. Variáveis de ambiente ainda têm prioridade.

| Chave em FleetWatch | Uso |
|---|---|
| Monitoring:EnableLiveCollection | Desativada por padrão. Exige DemoMode=false, inventário autorizado, endereços explícitos e acesso de operador. |
| Monitoring:AllowedAddresses | Até 2.000 endereços IP unicast exatos. Sem faixas, descoberta por hostname ou consultas implícitas. |
| Monitoring:PrinterIntervalSeconds, TotemIntervalSeconds | De 10 a 86.400 segundos de espera após cada rodada do módulo. Uma rodada longa não se sobrepõe à próxima. |
| Monitoring:TimeoutSeconds, ConcurrencyPerModule | Limite por equipamento de 1 a 120 segundos e 1 a 16 consultas simultâneas por módulo. |
| Monitoring:RetentionDays | De 1 a 365 dias. O histórico antigo e alertas recuperados são limpos diariamente, mantendo a última tentativa, a última leitura válida e os alertas abertos. |
| Monitoring:PrematureReplacementAbove | O nível anterior do toner ou da unidade de imagem deve superar esse valor, de 0 a 69%. Padrão 15. Administradores podem alterá-lo em Configurações. Reinicie para aplicar. |
| Protocols | Porta SNMP, limites de insumos e de tempo, e TotemProfiles por categoria. |
| Operators:Administrator, MaintenanceOperator, Viewer | Cada conta tem Name distinto e PasswordHash do ASP.NET Core. Não há credenciais padrões. |

Gere o hash com FleetWatch.Web.exe --hash-password no terminal. Forneça o hash em configuração protegida, por exemplo FleetWatch__Operators__Administrator__PasswordHash, e defina o Name fora do repositório. Use identidades distintas para administração e manutenção. Forneça a comunidade SNMP de leitura ao ambiente do serviço em FLEETWATCH_SNMP_COMMUNITY. Restrinja o acesso aos arquivos e segredos. Nunca os grave em Git, telemetria ou logs.

Administradores podem cadastrar, editar, buscar e remover equipamentos e importar ou exportar CSV. Use UTF-8 separado por vírgula na ordem id,module,category,name,address,location. Um ID em branco é gerado. A importação aceita até 500 registros e 512 KiB. Dados inválidos ou IDs duplicados cancelam toda a importação. A categoria printer pertence a printers. Totens aceita totem, panel, clock e categorias personalizadas com identificador curto. Um perfil correspondente é necessário para inspecionar uma categoria nova. Nome e localização são editáveis. Para trocar endereço, módulo ou categoria, retire o cadastro anterior e registre um novo ID. A remoção não cancela uma operação já enviada ao equipamento.

## Instalação e ciclo de vida no Windows

Use Windows compatível e o runtime .NET 10 para uma publicação dependente do runtime. A máquina de compilação precisa do SDK. Publique em uma pasta absoluta nova:

    dotnet restore FleetWatch.slnx --locked-mode
    dotnet publish src/FleetWatch.Web -c Release --no-restore -o C:\FleetWatchPublish

Copie [o exemplo Windows](../../config/appsettings.windows.example.json) para um caminho privado fora do projeto. Crie a pasta de dados antes da instalação. Dê à conta do serviço leitura do executável e do JSON, modificação na pasta de dados e restrinja outros usuários. Comece por localhost. Para acesso remoto, configure HTTPS com certificado confiável, firewall controlado e -AllowRemoteBinding nos comandos aplicáveis. Nunca exponha a demonstração sem autenticação à internet.

No Windows PowerShell como administrador:

    .\scripts\FleetWatch-Service.ps1 -Action Install -PublishDirectory C:\FleetWatchPublish -ConfigPath C:\FleetWatchConfig\settings.json
    .\scripts\FleetWatch-Service.ps1 -Action Start
    .\scripts\FleetWatch-Service.ps1 -Action Status

O padrão é LocalService. Para WMI remoto aprovado, informe uma identidade de serviço autorizada com -ServiceCredential. Evite ampliar permissões de firewall, WMI ou endpoints para forçar um teste. Consulte /health/live para disponibilidade do processo e /health/ready para prontidão do coletor. O Diagnóstico e os logs distinguem falhas de dispositivos e de coleta. O serviço usa o log de eventos do Windows.

**Backup ou restauração:** pare o serviço para liberar o bloqueio do SQLite. Execute o binário publicado com uma conta que pode ler a configuração e os dados. Use o mesmo DemoMode do serviço e um caminho separado protegido:

    .\FleetWatch.Web.exe --deployment-config C:\FleetWatchConfig\settings.json --backup C:\FleetWatchBackup\inventory.db
    .\FleetWatch.Web.exe --deployment-config C:\FleetWatchConfig\settings.json --restore C:\FleetWatchBackup\inventory.db

O backup não sobrescreve arquivos existentes. A restauração verifica a integridade do SQLite e as tabelas do FleetWatch. Se houver banco anterior, guarda uma cópia antes de substituí-lo. Reinicie e confira histórico e Diagnóstico. Quando possível, guarde backups em outro host.

**Atualização:** pare, faça backup, publique em outra pasta e execute -Action Update -PublishDirectory com o novo caminho. Inicie novamente. O script mantém binários anteriores e tenta voltar o executável se a inicialização falhar logo após a atualização. Para reverter uma migração incompatível, pare, restaure o backup compatível e selecione o pacote anterior. **Desinstalação:** -Action Uninstall remove o serviço e conserva configuração, versões e dados.

## Manutenção e limites da validação

O reinício vem desativado. Exige MaintenanceOperator, um único alvo explícito, confirmação com prazo, proteção anti-CSRF e auditoria. O reinício sintético exige EnableSyntheticRestart. Reinício real também exige Windows, DemoMode=false, EnableLiveWindowsRestart e mapa de ID para IPv4 exato em Maintenance:LiveTargets, igual ao inventário. Relógios ficam excluídos. Mantenha a operação real desativada até um piloto autorizado.

Solicitado registra a auditoria. Executado significa que o envio retornou com sucesso. Verificado exige evidência independente de reinício, disponível nesta versão só na simulação. Resultado incerto bloqueia repetição pelo painel até revisão da equipe. Uma resposta HTTP não confirma reinício.

O QA usa dados sintéticos e loopback. Para uma falha, compare o horário da última tentativa e leitura, confira a lista de endereços e a identidade, e verifique o protocolo no equipamento autorizado. Impressoras físicas, estações remotas e uma instalação real no Gerenciador de Serviços ainda precisam de validação separada.

### Transferir o painel local (Windows x64)

Execute `Build-Portable.cmd` no repositório em um PC Windows x64 com SDK do .NET 10. O script abre `data/FleetWatch-Portable`. A primeira compilação inicia em modo de demonstração. As atualizações preservam o banco, a configuração e o arquivo SNMP opcional dessa pasta portátil. O perfil de desenvolvimento não é importado. Pare a versão portátil antes de atualizar. Os binários anteriores ficam em `data/portable-build` para recuperação.

Com o aplicativo parado, copie a pasta inteira para uma nova pasta local em um PC Windows x64 confiável. Abra `FleetWatch.cmd` nesse PC. Mantenha a janela do servidor aberta. O aplicativo escolhe uma porta local livre e abre o navegador. Abra o mesmo arquivo novamente para voltar ao painel. O endereço pode mudar ao reiniciar. Para encerrar, use `Stop-FleetWatch.cmd` na mesma pasta e sessão do Windows ou Ctrl+C na janela do servidor. O uso portátil normal dispensa SDK, instalação e scripts do PowerShell. Quem tiver acesso à porta local terá acesso administrativo ao painel.

Cada cópia mantém um histórico independente. Evite mesclar pastas. O iniciador recusa caminhos de rede. Uma segunda abertura sinaliza a instância existente na mesma pasta e sessão do usuário. O bloqueio do banco continua impedindo gravações concorrentes. Em caso de `FW-LOCK`, encerre as cópias anteriores, inclusive serviços ou outras sessões que usem esse banco. Nunca apague o banco nem os arquivos de bloqueio. Após a compilação, teste com `powershell.exe -NoProfile -File scripts/Test-Portable.ps1`. O teste usa um perfil sintético separado e desativa a coleta.

Para SNMP automático em cópias confiáveis, use um objeto JSON em UTF-8 com um campo de texto `community` em `data/local/snmp.local.json`. O FleetWatch consulta a variável de ambiente, a credencial do Windows e por último esse arquivo. O Git ignora o arquivo, mas o conteúdo fica em texto simples. Restrinja o acesso, use uma comunidade somente de leitura e atualize todas as cópias ao trocá-la. Reinicie após alterações.

### Remoção de impressoras

Em Inventário → Equipamentos, administradores podem abrir **Remover todas as impressoras**. A contagem inclui as impressoras ocultas pela busca. Confirme e envie para removê-las em uma transação. Mudanças na lista cancelam a solicitação. Os totens permanecem e o histórico armazenado segue a política de retenção. Os IDs removidos ficam reservados e novos registros não herdam o histórico. Para atualizar a lista ou acrescentar uma unidade, use a atualização por número de série no CSV de impressoras e confira os endereços autorizados para coleta.
