# ADR 0002 — Monitoramento e limites de operação

[English](../../en/adr/0002-monitoring-runtime.md)

**Estado:** implementado na campanha MVP. Equipamentos físicos e registro do serviço Windows ainda exigem validação separada.

## Decisão

Executar um host ASP.NET Core com coletas independentes para impressoras e totens. O agendador aplica tempo limite cooperativo, cancelamento, concorrência limitada e lista de alvos exatos. A demonstração usa o mesmo inventário e armazenamento sem abrir coletores de rede. A normalização da Printer-MIB e a interpretação dos perfis Windows ficam nos adaptadores.

Usar SQLite para inventário, tentativas, coletas, alertas, eventos e auditoria de manutenção. Aplicar migrações numeradas em transações. Registrar tentativas e a última leitura válida em separado. A prontidão do coletor independe do resultado de um equipamento. Dados antigos aparecem como desatualizados. Uma consulta com falha não abre nem encerra por si só um alerta de condição. Um ID representa módulo, categoria e endereço fixos e é aposentado ao remover o equipamento, evitando atribuir histórico a outro dispositivo.

Usar sessões com contas e hashes de senha e políticas separadas para inventário/configuração e manutenção. Rever a validade do ticket quando senha ou função mudar após reinício. A manutenção exige ativação explícita, confirmação assinada de um único alvo e auditoria. O envio do reinício real não verifica o resultado final.

## Motivos

Um único serviço facilita inicialização, atualização, testes e backup. Coletas independentes permitem que um protocolo lento não atrase o outro módulo. Persistir tentativas e observações separadamente evita confundir tempo limite com falha de equipamento. A seleção de alvo e a autorização fora dos coletores protegem contra manutenção acidental ou não autorizada.

Uma fila externa, um banco genérico de métricas ou implantações independentes acrescentariam custo operacional desnecessário no ambiente inicial. Esta versão limita o histórico e o apresenta em tabelas. Monitoramento de disponibilidade por outro host e entrega externa de alertas podem ser avaliados separadamente.
