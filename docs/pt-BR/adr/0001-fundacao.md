# ADR 0001 — Fundação do FleetWatch

[English](../../en/adr/0001-foundation.md)

**Estado:** aprovado para o Marco 00. Integração real e implantação em produção estão pendentes.

## Decisão

Usar C# em .NET 10 LTS, ASP.NET Core Razor Pages, SQLite com o provedor leve Microsoft.Data.Sqlite e xUnit. Manter uma aplicação web implantável com separação interna entre Core, Storage e Web. Os dados específicos de impressoras e totens ficam em módulos separados com um contrato comum de tentativas e observações. Nesta etapa, o host web compõe as observações sintéticas e o SQLite armazena apenas o inventário.

Usar arquivos de recursos e localização por requisição do ASP.NET Core. Carregar configurações opcionais e PNG local com limites fora do código rastreado. Usar a mesma compilação e testes no Windows e no Linux. Reinícios serão um fluxo futuro com autorização própria.

## Motivos e alternativas

A hospedagem como serviço do Windows atende ao uso sem intervenção na intranet e a demonstração pode rodar sem APIs de administração do Windows. O Razor Pages reúne interface e servidor em uma aplicação. O SQLite local atende a um único host e dispensa provisionar um servidor de banco. O provedor e o SQL explícito atendem à tabela de inventário sem adicionar um ORM.

O FastAPI serviria ao mesmo produto com um adaptador Windows e supervisão de serviço definida à parte. Uma SPA dedicada acrescentaria outra camada de compilação e implantação para funcionalidades que o painel inicial pode entregar no servidor. Um banco cliente-servidor faz sentido se precisar ficar remoto ou se vários gravadores independentes precisarem de alta concorrência.

## Consequências

Valide a identidade do serviço, o comportamento do WMI e impressoras SNMP representativas antes de definir os adaptadores. Ao implementar coletas, use intervalos independentes e concorrência limitada. Exija autorização para exposição do painel real e operações de manutenção. Adote migrações e política de retenção ao persistir leituras e eventos.
