# Roteiro

[English](../en/roadmap.md)

| Marco | Entrega e critério de saída |
|---|---|
| 00 — Fundação e base de engenharia | Compilação local, painel sintético dos dois módulos, configuração e localização, inventário persistente, testes, CI e revisão da pessoa responsável. |
| 01 — Núcleo compartilhado de monitoramento | Coletas independentes com limites de concorrência, estado do coletor, persistência de tentativas e observações, interfaces de leitura, retenção e testes sintéticos de recuperação. |
| 02 — Monitoramento de impressoras | Piloto autorizado com modelos representativos. Alcance, latência, insumos via SNMP, limites, suspeitas de troca, inventário com busca e ordenação e exportação CSV. |
| 03 — Monitoramento de totens | Piloto Windows autorizado com uma identidade de serviço. Alcance, sessões, aplicativos configuráveis, filas de impressão, relógios e painéis, e eventos por equipamento. |
| 04 — Painel unificado e histórico operacional | Tela de prioridade entre módulos, histórico e atualidade das leituras. Separar suspeitas de confirmações e mostrar os motivos das falhas. |
| 05 — Implantação, configuração e administração | Instalação e recuperação do serviço, backup e restauração, autorização e diagnóstico de implantação. Desenhar o fluxo de manutenção com autorização própria. |
| 06 — Validação do MVP e lançamento público | Comparar os dois módulos com os requisitos de paridade, revisar arquivos e histórico públicos, finalizar licença e distribuição aprovadas, e validar instalação e reversão. |

A ordem é provisória. Os dois adaptadores podem ser investigados em paralelo depois de validar os contratos compartilhados. Valide cedo a identidade de serviço dos totens para que o acesso WMI não atrase o MVP. Os dois módulos precisam passar na validação antes de substituir os painéis anteriores. Inicie o Marco 01 só depois da revisão do Marco 00.
