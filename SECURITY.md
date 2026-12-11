# Security and privacy

[Português (Brasil)](#português-brasil)

- Keep secrets, workplace source and images, real inventories, employee or patient information, device readings, exports, logs, deployment settings, and databases out of Git. Ignore rules are a convenience. Review each outgoing commit, including history, before pushing.
- Store deployment files outside the checkout. Restrict the service identity to its own data directory and to the minimum device permissions approved by the deployment owner. Treat logos and settings as administrator-controlled input.
- The default loopback demo may be viewed without an account. Administrative UI and maintenance require distinct roles. Non-loopback administration and live operation require HTTPS. Live targets must be explicitly approved, and restart is independently disabled by default. See the [operations guide](docs/en/operations.md).
- Report suspected exposure privately to the repository owner using an approved channel. Avoid including raw credentials, data, or device inventories in the report. If a secret was committed, stop publication and arrange rotation with its owner.

## Português (Brasil)

- Mantenha fora do Git segredos, código e imagens do trabalho, inventários reais, informações de funcionários ou pacientes, leituras, exportações, logs, configuração de implantação e bancos. As regras de exclusão ajudam. Revise cada commit que será enviado, incluindo o histórico.
- Guarde arquivos de implantação fora do checkout. Limite a identidade do serviço à sua pasta de dados e às permissões mínimas em equipamentos aprovadas pela administração. Identidade visual e configuração são entradas controladas por administradores.
- A demonstração padrão em loopback pode ser vista sem conta. Administração e manutenção têm funções distintas. Acesso administrativo remoto e operação real exigem HTTPS. Alvos reais precisam de aprovação explícita. Reinícios vêm desativados e seguem autorização própria. Veja o [guia de operação](docs/pt-BR/operacao.md).
- Informe suspeitas de exposição de forma privada à pessoa responsável pelo repositório, por um canal aprovado. Evite incluir credenciais, dados brutos ou inventários no relato. Se um segredo entrar em um commit, interrompa a publicação e combine a rotação com a pessoa responsável.
