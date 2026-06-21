# Documento tecnico - CRI 24E2453531

## Objetivo

Apresentar a calculadora local de precificacao do CRI 24E2453531 e os principais resultados do case para a data-base de 22/06/2026. O modelo permite calcular PU a partir de uma taxa real IPCA+ e resolver a taxa implicita a partir de um PU alvo.

## Premissas adotadas

A data-base de referencia e 22/06/2026. A taxa de desconto do case e IPCA + 10,0000% a.a., em base 365 dias corridos. O VNA e atualizado pelo IPCA observado ate a data-base, sem projecao de IPCA futuro no fluxo base. O cronograma TAI define as amortizacoes programadas. Amortizacoes extraordinarias historicas ja observadas entram no historico; eventos futuros como cash sweep, recomposicao de cobertura e resgate antecipado nao sao projetados.

## Fluxo de caixa utilizado

O fluxo combina saldo atualizado, juros reais do periodo, amortizacao programada, amortizacao extraordinaria historica e saldo apos pagamento. A primeira parcela historica incorpora juros ao saldo quando aplicavel. Parcelas com aniversario economico menor ou igual a data-base nao entram no valor presente.

## Metodologia de desconto

Cada fluxo futuro e descontado pelo prazo em dias corridos entre a data-base e o aniversario economico da parcela. A curva PAR usa a taxa real de emissao de 9,0000% a.a.; a curva MTM usa a taxa informada ou a taxa implicita resolvida pelo PU alvo.

## Resultado da precificacao

Para 22/06/2026 e IPCA + 10,0000% a.a., o PU MTM e R$ 961,87025178. O PU PAR e R$ 1.014,88756891. O VNA na data-base e R$ 1.013,21162619. A duration modificada e 5,7969, a convexidade e 46,6130, e o primeiro fluxo futuro ocorre em 15/07/2026.

## Arquitetura da calculadora

A aplicacao e um executavel .NET 8 com API HTTP local nas portas 5050 a 5060. O frontend e um arquivo HTML/JavaScript servido pela propria aplicacao. Os dados de seed ficam em `src/CriCalculator/Data` e alimentam IPCA, calendario, TAI e eventos historicos. Um banco SQLite local pode ser criado como cache de execucao, mas nao e necessario versiona-lo.

## Analise qualitativa

A operacao conta com patrimonio separado, lastro imobiliario, mecanismos de cobertura, fundos de reserva/despesas e monitoramento por indice de cobertura. Esses elementos reduzem risco operacional e de credito, mas nao eliminam riscos de performance dos recebiveis, liquidez, concentracao, execucao de garantias e eventos de amortizacao antecipada.

## Principais conclusoes

O modelo entrega uma trilha auditavel entre VNA, fluxo, fatores e PU. A diferenca entre PU MTM e PU PAR reflete a taxa de desconto de mercado frente a curva contratual. O resultado deve ser interpretado dentro das premissas do fluxo base, sem projecao de eventos extraordinarios futuros.
