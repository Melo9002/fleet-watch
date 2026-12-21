# FleetWatch

[English](README.md)

O FleetWatch é uma plataforma leve, modular e auto-hospedada para equipes de TI monitorarem infraestrutura. **Impressoras** e **Totens** são módulos obrigatórios do MVP. O módulo de totens inclui terminais Windows, painéis e equipamentos simples, como relógios.

O FleetWatch inclui consultas ICMP/SNMP de impressoras e inspeção de estações Windows, inventário e histórico persistentes, painel operacional e administração por função. A demonstração padrão usa os dois módulos sem consultar equipamentos reais. A instalação como serviço está disponível por script. A validação com hardware real e com a identidade de serviço prevista ainda exige um piloto autorizado.

## Versão portátil para Windows x64

Abra `FleetWatch.cmd` dentro de **FleetWatch-Portable**. O painel abre automaticamente. Mantenha a janela do servidor aberta. Use `Stop-FleetWatch.cmd` para parar antes de copiar a pasta inteira para um PC confiável. Para gerar ou atualizar essa pasta a partir do código, execute `Build-Portable.cmd` com o SDK do .NET 10. [Dados e credenciais](docs/pt-BR/operacao.md#transferir-o-painel-local-windows-x64).

## Início rápido

Instale o Git e o [.NET 10 SDK](https://learn.microsoft.com/pt-br/dotnet/core/install/windows). O global.json fixa a faixa 10.0.4xx do SDK.

    dotnet restore FleetWatch.slnx --locked-mode
    dotnet run --project src/FleetWatch.Web --no-restore -- --urls http://localhost:5078

Abra [localhost:5078](http://localhost:5078). Use os links no cabeçalho para alternar entre inglês e português do Brasil. O modo de demonstração vem ativado e usa endereços reservados para documentação. Nenhum equipamento é consultado.

## Guias do projeto

- [Escopo, arquitetura, configuração, desenvolvimento e solução de problemas](docs/pt-BR/guia.md)
- [Demonstração, módulos, acesso e instalação no Windows](docs/pt-BR/operacao.md)
- [Evidências da campanha MVP](docs/pt-BR/campanha.md)
- [Decisões da fundação](docs/pt-BR/adr/0001-fundacao.md) · [Decisões de monitoramento](docs/pt-BR/adr/0002-monitoramento.md)
- [Roteiro](docs/pt-BR/roteiro.md) · [Histórico de mudanças](CHANGELOG.md#português-brasil)
- [Como contribuir](CONTRIBUTING.md#português-brasil) · [Segurança e privacidade](SECURITY.md#português-brasil) · [Instruções para agentes](AGENTS.md#português-brasil)

O FleetWatch está disponível sob a [Licença MIT](LICENSE). As dependências de terceiros mantêm suas próprias licenças.
