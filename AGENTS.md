# FleetWatch repository instructions

- Keep printers and totems first-class. Share inventory, attempts, timestamps, and persistence conventions. Put interpretation and protocol specifics in the relevant module.
- A failed query must preserve the last successful observation. Keep collector availability, device condition, freshness, and event certainty independent.
- Work from synthetic fixtures unless the owner explicitly authorizes the environment and activity. Do not run live collection or maintenance as part of development QA. Keep legacy code, workplace identifiers, real telemetry, and secrets out of the repository.
- Preserve the English and pt-BR resources and documentation together. Describe shipped behavior separately from the roadmap.
- Before proposing changes, run locked restore, Release build, tests, and format verification from the repository root. Review every outgoing Git commit for confidentiality and source provenance. Do not select a license or start the next milestone without owner approval.

## Português (Brasil)

- Trate impressoras e totens como módulos de primeira classe. Compartilhe inventário, tentativas, horários e convenções de persistência. Mantenha interpretação e detalhes de protocolo no módulo correspondente.
- Uma consulta com falha deve preservar a última observação válida. Separe disponibilidade do coletor, condição do equipamento, atualidade e certeza do evento.
- Use dados sintéticos, exceto quando a pessoa responsável autorizar explicitamente o ambiente e a atividade. Não execute coleta real nem manutenção no QA de desenvolvimento. Mantenha código legado, identificadores do trabalho, telemetria real e segredos fora do repositório.
- Mantenha recursos e documentação em inglês e pt-BR juntos. Separe o que está disponível do que está no roteiro.
- Antes de propor mudanças, rode restauração com lock, compilação Release, testes e verificação de formatação na raiz. Revise cada commit de saída quanto à confidencialidade e procedência do código. Não escolha a licença nem inicie o próximo marco sem aprovação.
