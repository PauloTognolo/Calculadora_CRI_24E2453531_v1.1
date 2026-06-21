using System.Globalization;
using System.Diagnostics;
using System.Text.Json;

var root = FindProjectRoot();
var dataDir = ProjectPaths.GetDataDirectory();
var dbPath = Path.Combine(Path.GetTempPath(), $"cri-tests-{Guid.NewGuid():N}.db");

try
{
    var engine = new CriEngine(dbPath, dataDir);
    engine.Initialize();

    var dataBase = new DateOnly(2026, 6, 15);
    var result = engine.PriceFromRate(dataBase, 0.09m);
    var rows = result.Fluxo;
    var futureRows = rows.Where(x => x.AnniversaryDate > dataBase).ToList();
    var firstFuture = futureRows[0];
    var secondFuture = futureRows[1];
    var sameDayRow = rows.Single(x => x.AnniversaryDate == dataBase);

    AssertNear(result.Pu, result.PuPar, 0.000001m, "PU_MTM deve ser igual ao PU_PAR na taxa de emissao em RealCurveMode.");
    Assert(result.PuParSource == "sum_dynamic_real_curve_par_cashflows", "PU PAR deve declarar a fonte dinamica correta.");
    Assert(result.FutureCashflowCount == futureRows.Count, "FutureCashflowCount deve refletir apenas fluxos futuros.");
    Assert(result.FirstFutureAnniversaryDate == new DateOnly(2026, 7, 15), "Primeiro aniversario futuro esperado em 2026-07-15.");
    AssertNear(result.FirstFutureParCashflow, 9.91164514m, 0.000001m, "FirstFutureParCashflow inesperado.");
    AssertNear(result.FirstFutureDiscountFactorPar, 1.00710824279396m, 0.000000000001m, "FirstFutureDiscountFactorPar inesperado.");
    AssertNear(firstFuture.VnaUpdated, 1011.845m, 0.001m, "VNA futuro de 2026-07-15 deve partir do saldo real da data-base.");
    Assert(firstFuture.VnaUpdated < 1017m, "VNA futuro de 2026-07-15 nao pode conter IPCA futuro.");
    Assert(secondFuture.VnaUpdated < 1017m, "VNA futuro de 2026-08-15 nao pode conter IPCA futuro.");
    Assert(firstFuture.ExtraordinaryAmortization == 0m, "Amortizacao extraordinaria futura deve ser zero no fluxo-base.");
    Assert(firstFuture.Vne > 0m, "VNE nao pode ser exportado como zero.");
    Assert(sameDayRow.IsPast, "Fluxo com AnniversaryDate igual a data-base deve ser marcado como passado.");
    Assert(sameDayRow.MtmCashflow == 0m, "Fluxo com AnniversaryDate <= data-base nao pode entrar no PU.");

    var adjustedPaymentRow = rows.Single(x => x.AnniversaryDate == new DateOnly(2026, 8, 15));
    Assert(adjustedPaymentRow.PaymentDate == new DateOnly(2026, 8, 17), "Caso de teste requer PaymentDate ajustado para dia util.");
    Assert(adjustedPaymentRow.PeriodDays == 31, "DCP deve usar AnniversaryDate economica, nao PaymentDate ajustado.");
    var expectedDiscountFactor = Pow(1m + 0.09m, (adjustedPaymentRow.AnniversaryDate.DayNumber - dataBase.DayNumber) / 365m);
    AssertNear(adjustedPaymentRow.DiscountFactorPar, expectedDiscountFactor, 0.000000000001m, "Fator de desconto deve usar AnniversaryDate.");

    var futureMtmSum = futureRows.Sum(x => x.MtmCashflow);
    AssertNear(result.Pu, futureMtmSum, 0.000001m, "PU deve somar apenas fluxos futuros.");

    ValidateDynamicPuPar(engine);
    ValidateFiduciaryAgentReconciliation(engine);
    await ValidateApiEndpoints(root, dataBase);

    Console.WriteLine("CriCalculator.Tests: all regression checks passed.");
}
finally
{
    try
    {
        if (File.Exists(dbPath))
            File.Delete(dbPath);
    }
    catch (IOException)
    {
        // SQLite can keep the temp database briefly pooled after assertions pass.
    }
}

static string FindProjectRoot()
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null)
    {
        if (File.Exists(Path.Combine(dir.FullName, "Calculadora_CRI_24E2453531.sln")) &&
            Directory.Exists(Path.Combine(dir.FullName, "src", "CriCalculator", "Data")))
            return dir.FullName;

        dir = dir.Parent;
    }

    throw new DirectoryNotFoundException("Project root not found.");
}

static decimal Pow(decimal value, decimal exponent) =>
    (decimal)Math.Pow((double)value, (double)exponent);

static void ValidateDynamicPuPar(CriEngine engine)
{
    var june15 = new DateOnly(2026, 6, 15);
    var june22 = new DateOnly(2026, 6, 22);
    var first = engine.PriceFromRate(june15, 0.09m);
    var second = engine.PriceFromRate(june22, 0.09m);
    var third = engine.PriceFromRate(june15, 0.09m);

    AssertNear(first.Pu, first.PuPar, 0.000001m, "Teste A: PU deve bater com PU PAR em 2026-06-15.");
    AssertNear(first.PuPar, 1011.845296m, 0.000001m, "Teste A: PU PAR inesperado em 2026-06-15.");
    AssertNear(second.Pu, second.PuPar, 0.000001m, "Teste B: PU deve bater com PU PAR em 2026-06-22.");
    Assert(second.PuPar > first.PuPar, "Teste B: PU PAR de 2026-06-22 deve ser maior que 2026-06-15.");
    var expectedJune22 = 1011.84529642m * Pow(1m + 0.0058m, 7m / 30m) * Pow(1m + 0.09m, 7m / 365m);
    AssertNear(second.PuPar, expectedJune22, 0.000001m, "Teste B: PU PAR de 2026-06-22 deve acruar 7 dias.");
    Assert(second.FirstFutureAnniversaryDate == new DateOnly(2026, 7, 15), "Teste B: primeiro aniversario futuro deve ser 2026-07-15.");
    AssertNear(second.FirstFutureDiscountFactorPar, Pow(1m + 0.09m, 23m / 365m), 0.000000000001m,
        "Teste B: discount_factor_par deve usar 23 dias corridos.");
    AssertNear(first.PuPar, third.PuPar, 0.000001m, "Teste C: chamadas repetidas da mesma data-base devem ser estaveis.");
    Assert(second.PuPar != first.PuPar, "Teste C: data-base diferente deve retornar PU PAR diferente.");
}

static void ValidateFiduciaryAgentReconciliation(CriEngine engine)
{
    var dataBase = new DateOnly(2026, 6, 20);
    var result = engine.PriceFromRate(dataBase, 0.09m);
    var firstFuture = result.Fluxo.First(x => x.AnniversaryDate > dataBase);

    Assert(result.LastAnniversaryDate == new DateOnly(2026, 6, 15), "AF: ultimo aniversario deve ser 2026-06-15.");
    Assert(result.NextAnniversaryDate == new DateOnly(2026, 7, 15), "AF: proximo aniversario deve ser 2026-07-15.");
    Assert(result.DaysFromLastAnniversaryToDataBase == 5, "AF: dias entre ultimo aniversario e data-base deve ser 5.");
    Assert(result.DaysInCurrentIpcaPeriod == 30, "AF: DCT IPCA atual deve ser 30.");
    Assert(result.FirstFutureAnniversaryDate == new DateOnly(2026, 7, 15), "AF: primeiro fluxo futuro deve ser 2026-07-15.");
    AssertNear(result.FirstFutureDiscountFactorPar, Pow(1m + 0.09m, 25m / 365m), 0.000000000001m,
        "AF: desconto PAR do primeiro fluxo deve usar 25 dias.");
    AssertNear(result.Pu, result.PuPar, 0.000001m, "AF: PU MTM deve bater com PU PAR na taxa de emissao.");
    AssertNear(result.PuPar, 1014.01705722m, 0.05m, "AF: PU PAR deve reconciliar com tolerancia inicial.");
    AssertNear(firstFuture.VnaUpdated, result.VnaDataBase, 0.00000001m,
        "AF: primeiro fluxo futuro deve usar VNA atualizado ate a data-base.");
    Assert(firstFuture.VnaUpdated > result.VnaAfterLastAnniversary, "AF: VNA da data-base deve incluir IPCA pro-rata.");

    var impliedIpca = Pow(
        1014.01705722m / (result.VnaAfterLastAnniversary * result.RealAccrualFactorToDataBase),
        result.DaysInCurrentIpcaPeriod / (decimal)result.DaysFromLastAnniversaryToDataBase) - 1m;
    Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
        $"AF implied monthly IPCA for 2026-06-20 reconciliation: {impliedIpca:P8}"));
}

static async Task ValidateApiEndpoints(string root, DateOnly dataBase)
{
    var serverDll = Path.Combine(root, "src", "CriCalculator", "bin", "Debug", "net8.0", "server.dll");
    if (!File.Exists(serverDll))
        serverDll = typeof(CriEngine).Assembly.Location;

    using var server = Process.Start(new ProcessStartInfo
    {
        FileName = "dotnet",
        ArgumentList = { serverDll },
        WorkingDirectory = root,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        UseShellExecute = false,
        CreateNoWindow = true
    }) ?? throw new InvalidOperationException("Nao foi possivel iniciar o servidor para testes HTTP.");

    try
    {
        var baseUrl = await ReadApiUrl(server);
        using var http = new HttpClient();
        var precificarJson = await http.GetStringAsync($"{baseUrl}/api/precificar?data_base={dataBase:yyyy-MM-dd}&taxa=0.09");
        var fluxoJson = await http.GetStringAsync($"{baseUrl}/api/fluxo?data_base={dataBase:yyyy-MM-dd}&taxa=0.09");
        var precificarJune22Json = await http.GetStringAsync($"{baseUrl}/api/precificar?data_base=2026-06-22&taxa=0.09");
        var fluxoJune22Json = await http.GetStringAsync($"{baseUrl}/api/fluxo?data_base=2026-06-22&taxa=0.09");

        using var precificarDoc = JsonDocument.Parse(precificarJson);
        using var fluxoDoc = JsonDocument.Parse(fluxoJson);
        using var precificarJune22Doc = JsonDocument.Parse(precificarJune22Json);
        using var fluxoJune22Doc = JsonDocument.Parse(fluxoJune22Json);
        var precificarRow = FirstFutureRow(precificarDoc.RootElement.GetProperty("fluxo"), dataBase);
        var fluxoRow = FirstFutureRow(fluxoDoc.RootElement.GetProperty("rows"), dataBase);
        var fluxoJune22Row = FirstFutureRow(fluxoJune22Doc.RootElement.GetProperty("rows"), new DateOnly(2026, 6, 22));

        AssertNear(JsonDecimal(precificarRow, "vnaUpdated"), JsonDecimal(fluxoRow, "vnaUpdated"), 0.00000001m,
            "/api/precificar e /api/fluxo devem retornar o mesmo VNA na primeira linha futura.");
        AssertNear(JsonDecimal(precificarRow, "interestFactor"), JsonDecimal(fluxoRow, "interestFactor"), 0.000000000001m,
            "/api/precificar e /api/fluxo devem retornar o mesmo interest_factor.");
        AssertNear(JsonDecimal(precificarRow, "parCashflow"), JsonDecimal(fluxoRow, "parCashflow"), 0.00000001m,
            "/api/precificar e /api/fluxo devem retornar o mesmo PAR_cashflow.");
        AssertNear(JsonDecimal(precificarRow, "mtmCashflow"), JsonDecimal(fluxoRow, "mtmCashflow"), 0.00000001m,
            "/api/precificar e /api/fluxo devem retornar o mesmo MTM_cashflow.");

        Assert(JsonDecimal(fluxoRow, "vnaUpdated") < 1017m, "/api/fluxo nao pode retornar VNA 1017+ em 2026-07-15.");
        Assert(JsonDecimal(fluxoRow, "interestFactor") != 0m, "/api/fluxo deve retornar interest_factor diferente de zero em linhas futuras.");
        Assert(JsonDecimal(fluxoRow, "discountFactorPar") != 0m, "/api/fluxo deve retornar discount_factor_par diferente de zero em linhas futuras.");
        Assert(JsonDecimal(fluxoRow, "parCashflow") != 0m, "/api/fluxo deve retornar par_cashflow diferente de zero em linhas futuras.");
        Assert(JsonDecimal(fluxoJune22Row, "discountFactorPar") != JsonDecimal(fluxoRow, "discountFactorPar"),
            "/api/fluxo deve recalcular discount_factor_par quando data_base muda.");

        var apiPuParJune15 = JsonDecimal(precificarDoc.RootElement, "puPar");
        var apiPuParJune22 = JsonDecimal(precificarJune22Doc.RootElement, "puPar");
        AssertNear(JsonDecimal(precificarDoc.RootElement, "pu"), apiPuParJune15, 0.000001m,
            "API Teste A: PU deve bater com PU PAR em 2026-06-15.");
        AssertNear(apiPuParJune15, 1011.845296m, 0.000001m, "API Teste A: PU PAR inesperado em 2026-06-15.");
        AssertNear(JsonDecimal(precificarJune22Doc.RootElement, "pu"), apiPuParJune22, 0.000001m,
            "API Teste B: PU deve bater com PU PAR em 2026-06-22.");
        Assert(apiPuParJune22 > apiPuParJune15, "API Teste B: PU PAR deve aumentar em 2026-06-22.");
        var expectedApiJune22 = 1011.84529642m * Pow(1m + 0.0058m, 7m / 30m) * Pow(1m + 0.09m, 7m / 365m);
        AssertNear(apiPuParJune22, expectedApiJune22, 0.000001m, "API Teste B: PU PAR deve incluir IPCA pro-rata ate data-base.");
        Assert(precificarJune22Doc.RootElement.GetProperty("firstFutureAnniversaryDate").GetString() == "2026-07-15",
            "API Teste B: firstFutureAnniversaryDate inesperado.");
        AssertNear(JsonDecimal(precificarJune22Doc.RootElement, "firstFutureDiscountFactorPar"), Pow(1m + 0.09m, 23m / 365m), 0.000000000001m,
            "API Teste B: firstFutureDiscountFactorPar deve usar 23 dias.");

        var precificarJune20Json = await http.GetStringAsync($"{baseUrl}/api/precificar?data_base=2026-06-20&taxa=0.09");
        var fluxoJune20Json = await http.GetStringAsync($"{baseUrl}/api/fluxo?data_base=2026-06-20&taxa=0.09");
        using var precificarJune20Doc = JsonDocument.Parse(precificarJune20Json);
        using var fluxoJune20Doc = JsonDocument.Parse(fluxoJune20Json);
        var fluxoJune20Row = FirstFutureRow(fluxoJune20Doc.RootElement.GetProperty("rows"), new DateOnly(2026, 6, 20));
        var apiPuParJune20 = JsonDecimal(precificarJune20Doc.RootElement, "puPar");
        Assert(precificarJune20Doc.RootElement.GetProperty("lastAnniversaryDate").GetString() == "2026-06-15",
            "API AF: lastAnniversaryDate inesperado.");
        Assert(precificarJune20Doc.RootElement.GetProperty("nextAnniversaryDate").GetString() == "2026-07-15",
            "API AF: nextAnniversaryDate inesperado.");
        Assert(precificarJune20Doc.RootElement.GetProperty("daysFromLastAnniversaryToDataBase").GetInt32() == 5,
            "API AF: dias desde ultimo aniversario inesperado.");
        AssertNear(JsonDecimal(precificarJune20Doc.RootElement, "firstFutureDiscountFactorPar"), Pow(1m + 0.09m, 25m / 365m), 0.000000000001m,
            "API AF: primeiro desconto PAR deve usar 25 dias.");
        AssertNear(JsonDecimal(precificarJune20Doc.RootElement, "pu"), apiPuParJune20, 0.000001m,
            "API AF: PU MTM deve bater com PU PAR.");
        AssertNear(apiPuParJune20, 1014.01705722m, 0.05m, "API AF: PU PAR deve reconciliar com Agente Fiduciario.");
        AssertNear(JsonDecimal(fluxoJune20Row, "vnaUpdated"), JsonDecimal(precificarJune20Doc.RootElement, "vnaDataBase"), 0.00000001m,
            "API AF: fluxo futuro deve usar VNA da data-base.");
    }
    finally
    {
        if (!server.HasExited)
        {
            server.Kill(entireProcessTree: true);
            await server.WaitForExitAsync();
        }
    }
}

static async Task<string> ReadApiUrl(Process server)
{
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
    while (!timeout.IsCancellationRequested)
    {
        var lineTask = server.StandardOutput.ReadLineAsync(timeout.Token).AsTask();
        var line = await lineTask;
        if (line is null)
            break;

        const string marker = "API: ";
        var index = line.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (index >= 0)
            return line[(index + marker.Length)..].TrimEnd('/');
    }

    var error = await server.StandardError.ReadToEndAsync();
    throw new TimeoutException($"Servidor nao informou URL da API. {error}");
}

static JsonElement FirstFutureRow(JsonElement rows, DateOnly dataBase)
{
    foreach (var row in rows.EnumerateArray())
    {
        var anniversaryDate = DateOnly.ParseExact(row.GetProperty("anniversaryDate").GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (anniversaryDate > dataBase)
            return row;
    }

    throw new InvalidOperationException("Nenhuma linha futura encontrada no JSON.");
}

static decimal JsonDecimal(JsonElement row, string propertyName) =>
    row.GetProperty(propertyName).GetDecimal();

static void Assert(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException(message);
}

static void AssertNear(decimal actual, decimal expected, decimal tolerance, string message)
{
    if (Math.Abs(actual - expected) > tolerance)
        throw new InvalidOperationException(
            string.Create(CultureInfo.InvariantCulture, $"{message} Actual={actual}, Expected={expected}, Tolerance={tolerance}"));
}
