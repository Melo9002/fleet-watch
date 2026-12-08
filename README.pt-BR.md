# FleetWatch

[English](README.md)

O FleetWatch é uma plataforma leve, modular e auto-hospedada para equipes de TI monitorarem infraestrutura. **Impressoras** e **Totens** são módulos obrigatórios do MVP. O módulo de totens inclui terminais Windows, painéis e equipamentos simples, como relógios.

O Marco 00 inclui um painel bilíngue em Razor Pages com equipamentos sintéticos, inventário SQLite, contratos de monitoramento, configuração de implantação e identidade visual opcional. Coletores reais, histórico de observações, detecção de trocas, ações operacionais e instalação como serviço do Windows estão no planejamento.

## Início rápido

Instale o Git e o [.NET 10 SDK](https://learn.microsoft.com/pt-br/dotnet/core/install/windows). O global.json fixa a faixa 10.0.4xx do SDK.

    dotnet restore FleetWatch.slnx --locked-mode
    dotnet run --project src/FleetWatch.Web --no-restore -- --urls http://localhost:5078

Abra [localhost:5078](http://localhost:5078). Use os links no cabeçalho para alternar entre inglês e português do Brasil. O modo de demonstração vem ativado e usa endereços reservados para documentação. Nenhum equipamento é consultado.

## Guias do projeto

- [Escopo, arquitetura, configuração, desenvolvimento e solução de problemas](docs/pt-BR/guia.md)
- [Decisões de arquitetura](docs/pt-BR/adr/0001-fundacao.md)
- [Roteiro](docs/pt-BR/roteiro.md) · [Histórico de mudanças](CHANGELOG.md#português-brasil)
- [Como contribuir](CONTRIBUTING.md#português-brasil) · [Segurança e privacidade](SECURITY.md#português-brasil) · [Instruções para agentes](AGENTS.md#português-brasil)

A pessoa responsável pelo projeto ainda não selecionou uma licença de software. Consulte-a antes de redistribuir o código ou os binários.
