# Acompanhamento do MVP

O Marco 00 foi aprovado. A campanha completa está autorizada; as etapas registram dependências e evidências. Consultas e manutenção em produção ficam fora da autorização de desenvolvimento.

| Etapa | Depende de | Evidência de conclusão | Estado |
|---|---|---|---|
| Monitoramento comum | Fundação | Migrações SQLite, tentativas e leituras persistentes, coletas limitadas, testes de falha/recuperação/retenção e prontidão. | Implementado e testado |
| Impressoras | Modelo comum | SNMP de leitura testado em loopback, insumos e suspeitas de troca visíveis na demonstração. | Implementado. Piloto com hardware pendente |
| Totens | Modelo comum | Checagem independente dos componentes, inventário agrupado e sessões e filas CIM simuladas. | Implementado. Piloto Windows e credenciais pendentes |
| Operação | Modelo comum | Testes HTTP reais de inventário, CSV, autenticação/CSRF, configuração, manutenção, histórico e idioma. | Implementado e testado com dados sintéticos |
| Implantação e QA | Módulos operacionais | Compilação e publicação Release, testes de backup e restauração, scripts Windows com SCM simulado e navegador. | Verificado localmente. Registro do serviço real pendente |
| Revisão da entrega | Todas as etapas | Revisão independente, correções testadas, verificação de privacidade e confirmação do remoto e CI na entrega. | Revisado. Consulte a CI publicada no GitHub Actions |

A pessoa responsável aprovou a [Licença MIT](../../LICENSE). Ainda falta validar impressoras e estações Windows representativas com identidades autorizadas. Nenhum reinício real faz parte do QA.

## Evidências locais

- A compilação Release terminou sem avisos nem erros. Os 93 casos xUnit passaram sem testes ignorados. A restauração com lock passou, o NuGet não apontou dependências diretas ou transitivas vulneráveis e os testes sintéticos dos scripts Windows passaram.
- Uma execução sintética leu 500 equipamentos com 1.000 consultas indexadas no SQLite em cerca de 11 ms e 1,6 MiB de alocações medidas no processo. É uma medição local, sem renderização HTTP, rede ou preenchimento do banco.
- No navegador, foram verificados inglês, português do Brasil, filtros de impressoras, ordenação por toner preto e histórico do equipamento. Importação e configuração autenticadas foram verificadas separadamente por testes HTTP.
- ID retirado, credencial rotacionada e coletor rápido desatualizado com outro coletor lento têm testes de regressão após a revisão independente.
