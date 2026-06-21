# Calculadora CRI 24E2453531

## Visao geral

Este projeto implementa uma calculadora local de precificacao do CRI 24E2453531, da 100a emissao da Canal Companhia de Securitizacao, lastreado em creditos imobiliarios devidos pela FGR Incorporacoes S.A.

A aplicacao permite informar uma taxa real IPCA+ para obter o PU de mercado, ou informar um PU alvo para resolver a taxa implicita correspondente. A interface roda localmente no navegador e se comunica com uma API C#/.NET 8.

## Funcionalidades

- Taxa -> PU.
- PU -> taxa.
- PU MTM.
- PU PAR.
- VNA na data-base.
- Fluxo de caixa detalhado.
- Exportacao CSV.
- Graficos de juros, amortizacao e saldo.
- Auditoria de premissas, fatores, VNA, juros e amortizacoes.

## Metodologia resumida

O VNA e atualizado pelo IPCA observado ate a data-base. Os fluxos futuros sao projetados em termos reais, com desconto por taxa real IPCA+. Os juros usam base de 365 dias corridos e a amortizacao segue o cronograma TAI. Amortizacoes extraordinarias historicas ja observadas sao consideradas, mas cash sweep futuro, recomposicao de cobertura e resgate antecipado futuro nao sao projetados no fluxo base.

O codigo chama essa logica internamente de RealCurveMode, mas a metodologia financeira e precificacao em termos reais com desconto por taxa IPCA+.

## Requisitos

- .NET 8 SDK para desenvolvimento.
- .NET 8 Runtime para execucao publicada.
- Navegador moderno.

## Como rodar

```bash
git clone <URL_DO_REPOSITORIO>
cd cri-24e2453531-calculadora
dotnet restore
dotnet run --project src/CriCalculator/CriCalculator.csproj
```

A aplicacao sobe um servidor local em:

```text
http://127.0.0.1:5050
```

Se a porta 5050 estiver ocupada, o servidor tenta automaticamente as portas 5051 a 5060.

## Como testar

```bash
dotnet test
```

Este repositorio tambem inclui uma suite de regressao em console, usada para validar os calculos do case e os endpoints locais:

```bash
dotnet run --project tests/CriCalculator.Tests/CriCalculator.Tests.csproj
```

Essas verificacoes cobrem fluxo, TAI, PU, VNA, fatores de desconto, endpoints HTTP e consistencia entre PU MTM e PU PAR.

## Como publicar para Windows

```bash
dotnet publish src/CriCalculator/CriCalculator.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o ./publish/win-x64
```

A publicacao acima e framework-dependent e exige .NET 8 Runtime instalado na maquina de destino.

## Exemplo do case

- Data-base: 22/06/2026.
- Taxa de desconto: IPCA + 10,0000% a.a.
- PU MTM: R$ 961,87025178.
- PU PAR: R$ 1.014,88756891.
- VNA na data-base: R$ 1.013,21162619.
- Duration modificada: 5,7969.
- Convexidade: 46,6130.
- Primeiro fluxo futuro: 15/07/2026.
- Base de calculo: 365 dias corridos.

## Estrutura do projeto

- `src/CriCalculator`: aplicacao principal C#/.NET 8, API local, engine de calculo, dados de seed e frontend em `wwwroot`.
- `tests/CriCalculator.Tests`: regressao de calculo e endpoints.
- `docs`: documento tecnico, metodologia de precificacao e analise qualitativa.
- `examples`: resultado de referencia do case e amostra de fluxo.

## Instrucoes Git

```bash
git init
git add .
git commit -m "Initial CRI pricing calculator"
git branch -M main
git remote add origin https://github.com/<usuario>/<repositorio>.git
git push -u origin main
```

Nao execute `git push` antes de configurar o repositorio remoto correto.

## Observacoes

Esta ferramenta foi desenvolvida para fins de case tecnico. Ela nao constitui recomendacao de investimento. Os resultados dependem das premissas, dados de entrada e eventos historicos incorporados ao modelo.
