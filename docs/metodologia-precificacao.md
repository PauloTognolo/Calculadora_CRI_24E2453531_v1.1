# Metodologia de precificacao

## Apuracao do VNA

O VNA parte do valor nominal de emissao e e atualizado pelo IPCA observado conforme a regra contratual. A implementacao usa a curva base deflacionada para reduzir drift de arredondamento e recalcula o VNA por fator acumulado truncado, preservando auditabilidade linha a linha.

## IPCA ate a data-base

Entre o ultimo aniversario economico e a data-base, o IPCA mensal observado e apropriado pro rata pelo numero de dias corridos aplicavel. Esse ajuste permite que o PU responda dinamicamente a mudancas na data-base.

## Fluxo futuro em termos reais

Os fluxos posteriores a data-base sao tratados em termos reais. Nao ha projecao de IPCA futuro no fluxo base; a taxa real IPCA+ e usada como taxa de desconto.

## Desconto por taxa IPCA+

Para cada parcela futura, o prazo e a diferenca exata de dias corridos entre o aniversario economico e a data-base. O fator de desconto e calculado por `(1 + taxa)^(dias/365)`.

## PU MTM

O PU MTM e a soma dos fluxos futuros descontados pela taxa real de mercado informada ou inferida.

## PU PAR

O PU PAR e a soma dos fluxos futuros descontados pela taxa real contratual de emissao, de 9,0000% a.a., preservando a mesma data-base e a mesma estrutura de fluxo.

## Taxa implicita

Quando o usuario informa um PU alvo, a calculadora resolve a taxa real que iguala a soma dos fluxos descontados ao PU informado.

## Limitacoes do modelo

O modelo nao projeta cash sweep futuro, recomposicao de cobertura, resgate antecipado futuro ou mudancas de comportamento da carteira. Amortizacoes extraordinarias historicas sao consideradas apenas quando ja observadas nos dados. O resultado depende da qualidade dos arquivos de seed e das premissas de calendario, IPCA e TAI.
