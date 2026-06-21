# Premissas de Calculo - CRI 24E2453531

## 1. Hierarquia de fontes

A calculadora segue a seguinte hierarquia de fontes:

1. Termo de Securitizacao e seus aditamentos, como fonte primaria e contratual.
2. Informacoes operacionais observadas e reconciliadas a partir dos fluxos historicos.
3. Convencoes de mercado ANBIMA/B3 e praticas usuais de renda fixa local, apenas quando o Termo for omisso.

Sempre que houver conflito entre uma convencao de mercado e o Termo, prevalece a regra contratual.

## 2. Dados confirmados da emissao

- Codigo: 24E2453531
- Emissora: Canal Companhia de Securitizacao
- Devedora: FGR Incorporacoes S.A.
- Lastro: Nota Comercial
- Classe: Senior
- Data de emissao: 29/05/2024
- Data de liquidacao financeira inicial considerada na engine: 07/06/2024
- Data de vencimento: 18/06/2041
- VNU inicial: R$ 1.000,00
- Quantidade: 183.000 CRIs
- Volume final: R$ 183.000.000,00
- Remuneracao: IPCA + 9,00% a.a.
- Regime de juros: exponencial, cumulativo, pro rata temporis, base 365 dias corridos
- Pagamentos: mensais, no dia 15 ou proximo dia util
- Primeiro aniversario: 15/06/2024
- Inicio da amortizacao: 15/07/2024
- Fundo de Reserva: R$ 3.512.678,57
- Cobertura minima: 135%
- Cash Sweep: 100% do saldo remanescente na Conta Centralizadora apos a cascata de pagamentos

## 3. Datas economicas e datas de pagamento

A engine separa duas datas para cada fluxo:

- AnniversaryDate: data economica do fluxo, normalmente dia 15 de cada mes.
- PaymentDate: data de pagamento ajustada para dia util.

A AnniversaryDate e usada para calculo de juros, DCP, desconto e identificacao de fluxos passados e futuros. A PaymentDate e usada apenas para exibicao e liquidacao operacional.

Essa separacao evita distorcoes quando o dia 15 cai em fim de semana ou feriado.

## 4. Atualizacao monetaria pelo IPCA

O VNA e atualizado pelo IPCA conforme a regra contratual da emissao.

No modo padrao da calculadora, chamado RealCurveMode:

- o IPCA e aplicado apenas ate a data-base;
- o objetivo e apurar corretamente o VNA vigente na data-base;
- apos a data-base, a engine nao projeta IPCA futuro nos fluxos;
- os fluxos futuros sao tratados em termos reais.

Quando o indice oficial ainda nao estiver disponivel para a data-base, a engine pode utilizar projecao apenas para completar a apuracao do VNA ate a data-base. Essa projecao e uma premissa operacional e deve ser identificada como tal.

A projecao de IPCA nao e usada para inflar todos os fluxos futuros no RealCurveMode.

## 5. Juros

A remuneracao real da emissao e de 9,00% a.a.

Os juros sao calculados de forma exponencial, cumulativa, pro rata temporis e em base 365 dias corridos.

Fator de juros do periodo:

```text
(1 + 0,09)^(dc/365) - 1
```

onde `dc` e o numero de dias corridos entre as AnniversaryDates economicas do periodo.

Os juros incidem sobre o VNA do periodo.

## 6. Amortizacao programada

A amortizacao programada segue o cronograma TAI oficial da emissao.

Formula:

```text
AM_i = TAI_i x VNA_i
```

onde `AM_i` e a amortizacao programada do periodo, `TAI_i` e o percentual de amortizacao previsto no cronograma e `VNA_i` e o saldo atualizado/base do periodo.

Os percentuais TAI incidem sobre o saldo remanescente, e nao sobre o VNU original da emissao. Portanto, a soma aritmetica dos percentuais TAI nao deve ser usada como validacao principal do modelo.

A validacao correta e: aplicacao correta do TAI em cada periodo, consistencia do saldo remanescente, liquidacao total do saldo no vencimento e ultima parcela com TAI de 100%, quando aplicavel.

## 7. Amortizacoes extraordinarias historicas

A engine considera amortizacoes extraordinarias historicas ja observadas e reconciliadas.

Essas amortizacoes foram deduzidas pela diferenca entre o pagamento total observado e a amortizacao programada calculada pelo TAI:

```text
Amortizacao Extraordinaria = Amortizacao Total Observada - (VNA x TAI)
```

Esses eventos historicos afetam o saldo remanescente e, portanto, alteram o fluxo futuro.

## 8. Cash Sweep e eventos futuros nao deterministicos

O Cash Sweep existe contratualmente, mas nao e projetado no fluxo-base.

Tambem nao sao projetados no fluxo-base: Cash Sweep futuro, Recomposicao de Cobertura futura, Resgate Antecipado Facultativo e Amortizacao Extraordinaria futura nao observada.

Esses eventos dependem de comportamento futuro dos recebiveis, da Conta Centralizadora e/ou de decisoes da devedora.

Por isso, o fluxo-base representa o cenario contratual deterministico apos considerar os eventos historicos ja observados.

Alerta exibido na aplicacao:

> Este modelo considera amortizacoes extraordinarias historicas ja observadas, mas nao projeta Cash Sweep, Recomposicao de Cobertura ou Resgate Antecipado futuro. Esses eventos podem reduzir significativamente a duration efetiva do CRI e alterar o PU.

## 9. RealCurveMode

O RealCurveMode e o modo padrao da calculadora.

A logica e:

1. Apurar o VNA ate a data-base usando o IPCA aplicavel e os eventos historicos conhecidos.
2. A partir da data-base, projetar o fluxo em termos reais.
3. Nao aplicar IPCA futuro nos fluxos projetados.
4. Calcular juros reais de 9,00% a.a. sobre o saldo real do periodo.
5. Calcular amortizacao programada como `TAI x VNA`.
6. Descontar os fluxos pela taxa real informada.

Esse modo evita dupla contagem de inflacao.

## 10. PU MTM

O PU MTM e o preco calculado com a taxa real informada pelo usuario.

Formula:

```text
PU_MTM = soma(FC_t / (1 + taxa_mtm)^(dc_t/365))
```

onde `FC_t` e o fluxo bruto futuro da data `t`, `dc_t` e o numero de dias corridos entre a data-base e a AnniversaryDate do fluxo, e `taxa_mtm` e a taxa real anual informada pelo usuario.

## 11. PU PAR

O PU PAR e calculado usando a taxa real de emissao, isto e, 9,00% a.a.

Formula:

```text
PU_PAR = soma(FC_t / (1 + 0,09)^(dc_t/365))
```

O PU PAR nao e um valor fixo. Ele varia com a data-base, pois os fatores de desconto mudam conforme o numero de dias corridos entre a data-base e cada fluxo futuro.

Na taxa de emissao de 9,00% a.a., o PU MTM deve ser igual ao PU PAR, exceto por diferencas residuais de arredondamento.

## 12. Taxa implicita

A taxa implicita e calculada a partir de um PU informado pelo usuario.

A engine utiliza Newton-Raphson com chute inicial de 9,00% a.a., maximo de 200 iteracoes e tolerancia de `1e-8`.

A taxa resultante e uma taxa real anual em base 365 dias corridos.

## 13. Calendario

O calendario e usado para determinar datas de pagamento ajustadas para dia util.

A data economica do fluxo permanece sendo a AnniversaryDate.

O calendario nao altera DCP economico, juros, desconto ou identificacao de fluxos futuros. Ele afeta apenas a data de pagamento operacional exibida na tela.

## 14. Limitacoes do modelo

O modelo nao deve ser interpretado como previsao completa do fluxo real futuro do CRI.

Principais limitacoes:

- nao projeta Cash Sweep futuro;
- nao projeta Recomposicao de Cobertura futura;
- nao projeta Resgate Antecipado Facultativo;
- depende da qualidade dos dados historicos de amortizacoes observadas;
- pode apresentar diferencas residuais por arredondamento, truncamento e convencoes operacionais.
