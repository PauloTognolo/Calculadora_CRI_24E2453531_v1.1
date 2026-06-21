using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

const string Version = "1.1.0";
const int MinPort = 5050;
const int MaxPort = 5060;
const decimal DefaultCouponRate = 0.09m;

var culture = CultureInfo.InvariantCulture;
var projectRoot = ProjectPaths.GetProjectRoot();
var webRoot = ProjectPaths.GetWebRootDirectory();
var dataDir = ProjectPaths.GetDataDirectory();
var dbPath = Path.Combine(projectRoot, "cri_data.db");
var engine = new CriEngine(dbPath, dataDir);
engine.Initialize();

Console.WriteLine("Calculadora CRI 24E2453531");
Console.WriteLine($"Project root: {projectRoot}");
Console.WriteLine($"Web root: {webRoot}");
Console.WriteLine($"Data dir: {dataDir}");
Console.WriteLine("Pressione Ctrl+C para encerrar.");

var started = false;
for (var port = MinPort; port <= MaxPort; port++)
{
    if (await TryRunServer(engine, port, projectRoot, webRoot))
    {
        started = true;
        break;
    }
}

if (!started)
{
    Console.Error.WriteLine($"Nenhuma porta disponivel entre {MinPort} e {MaxPort}.");
    Environment.Exit(1);
}

static bool IsPortConflict(Exception ex) =>
    ex switch
    {
        SocketException { SocketErrorCode: SocketError.AddressAlreadyInUse or SocketError.AccessDenied } => true,
        HttpListenerException hle => hle.ErrorCode is 32 or 48 or 183 or 10048 or 10013,
        _ => false
    };

async Task<bool> TryRunServer(CriEngine calc, int port, string root, string staticRoot)
{
    try
    {
        using var listener = new HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();
        Console.WriteLine($"Servidor HTTP iniciado com sucesso na porta {port}.");
        Console.WriteLine($"API: http://127.0.0.1:{port}");
        await RunHttpListenerLoop(listener, calc, port, root, staticRoot);
        return true;
    }
    catch (Exception ex) when (IsPortConflict(ex))
    {
        Console.WriteLine($"Porta {port} indisponivel: {ex.Message}");
        return false;
    }
    catch (HttpListenerException ex)
    {
        Console.WriteLine($"HttpListener indisponivel na porta {port} ({ex.ErrorCode}): {ex.Message}");
        try
        {
            Console.WriteLine($"Tentando fallback TcpListener em http://127.0.0.1:{port}");
            await RunTcpListener(calc, port, root, staticRoot);
            return true;
        }
        catch (Exception tcpEx) when (IsPortConflict(tcpEx))
        {
            Console.WriteLine($"Porta {port} indisponivel no fallback TCP: {tcpEx.Message}");
            return false;
        }
    }
}

async Task RunHttpListenerLoop(HttpListener listener, CriEngine calc, int port, string root, string staticRoot)
{
    while (listener.IsListening)
    {
        var ctx = await listener.GetContextAsync();
        _ = Task.Run(async () =>
        {
            try
            {
                await Handle(ctx, calc, port, root, staticRoot);
            }
            catch (Exception ex)
            {
                await WriteJson(ctx.Response, 500, new { erro = ex.Message });
            }
        });
    }
}

async Task RunTcpListener(CriEngine calc, int port, string root, string staticRoot)
{
    var tcp = new TcpListener(IPAddress.Loopback, port);
    tcp.Start();
    Console.WriteLine($"Servidor TCP iniciado com sucesso na porta {port}.");
    Console.WriteLine($"API: http://127.0.0.1:{port}");
    while (true)
    {
        var client = await tcp.AcceptTcpClientAsync();
        _ = Task.Run(async () => await HandleTcp(client, calc, port, root, staticRoot));
    }
}

async Task Handle(HttpListenerContext ctx, CriEngine calc, int port, string root, string staticRoot)
{
    var req = ctx.Request;
    var res = ctx.Response;
    AddCors(res);

    if (req.HttpMethod == "OPTIONS")
    {
        res.StatusCode = 204;
        res.Close();
        return;
    }

    var path = req.Url?.AbsolutePath.TrimEnd('/') ?? "";
    if (path == "")
    {
        await WriteFile(res, Path.Combine(staticRoot, "index.html"), "text/html; charset=utf-8");
        return;
    }

    if (path.Equals("/premissas.md", StringComparison.OrdinalIgnoreCase) || path.Equals("/api/premissas", StringComparison.OrdinalIgnoreCase))
    {
        await WriteFile(res, Path.Combine(root, "premissas.md"), "text/markdown; charset=utf-8");
        return;
    }

    if (path.Equals("/api/status", StringComparison.OrdinalIgnoreCase))
    {
        await WriteJson(res, 200, calc.Status(Version, port));
        return;
    }

    if (path.Equals("/api/fluxo", StringComparison.OrdinalIgnoreCase))
    {
        var dataBase = ParseDate(req.QueryString["data_base"]) ?? DateOnly.FromDateTime(DateTime.Today);
        var taxa = string.IsNullOrWhiteSpace(req.QueryString["taxa"])
            ? DefaultCouponRate
            : ParseDecimal(req.QueryString["taxa"]!);
        await WriteJson(res, 200, calc.BuildFlow(dataBase, taxa));
        return;
    }

    if (path.Equals("/api/precificar", StringComparison.OrdinalIgnoreCase))
    {
        var dataBase = ParseDate(req.QueryString["data_base"]) ?? DateOnly.FromDateTime(DateTime.Today);
        var taxaText = req.QueryString["taxa"];
        var puText = req.QueryString["pu"];
        PricingResult result;
        if (!string.IsNullOrWhiteSpace(taxaText))
        {
            var taxa = ParseDecimal(taxaText);
            result = calc.PriceFromRate(dataBase, taxa);
        }
        else if (!string.IsNullOrWhiteSpace(puText))
        {
            var pu = ParseDecimal(puText);
            result = calc.RateFromPrice(dataBase, pu);
        }
        else
        {
            await WriteJson(res, 400, new { erro = "Informe taxa ou pu." });
            return;
        }

        calc.SavePricing(result);
        await WriteJson(res, 200, result);
        return;
    }

    await WriteJson(res, 404, new { erro = "Endpoint nao encontrado." });
}

async Task HandleTcp(TcpClient client, CriEngine calc, int port, string root, string staticRoot)
{
    await using var stream = client.GetStream();
    using var reader = new StreamReader(stream, Encoding.ASCII, false, leaveOpen: true);
    var requestLine = await reader.ReadLineAsync();
    if (string.IsNullOrWhiteSpace(requestLine)) return;
    while (!string.IsNullOrEmpty(await reader.ReadLineAsync())) { }

    try
    {
        var parts = requestLine.Split(' ');
        var url = new Uri($"http://127.0.0.1:{port}" + parts[1]);
        var query = ParseQuery(url.Query);
        var path = url.AbsolutePath.TrimEnd('/');

        if (path == "")
        {
            await WriteTcpFile(stream, Path.Combine(staticRoot, "index.html"), "text/html; charset=utf-8");
            return;
        }

        if (path.Equals("/premissas.md", StringComparison.OrdinalIgnoreCase) || path.Equals("/api/premissas", StringComparison.OrdinalIgnoreCase))
        {
            await WriteTcpFile(stream, Path.Combine(root, "premissas.md"), "text/markdown; charset=utf-8");
            return;
        }

        if (path.Equals("/api/status", StringComparison.OrdinalIgnoreCase))
        {
            await WriteTcpJson(stream, 200, calc.Status(Version, port));
            return;
        }

        if (path.Equals("/api/fluxo", StringComparison.OrdinalIgnoreCase))
        {
            var dataBase = ParseDate(query.GetValueOrDefault("data_base")) ?? DateOnly.FromDateTime(DateTime.Today);
            var taxa = string.IsNullOrWhiteSpace(query.GetValueOrDefault("taxa"))
                ? DefaultCouponRate
                : ParseDecimal(query["taxa"]);
            await WriteTcpJson(stream, 200, calc.BuildFlow(dataBase, taxa));
            return;
        }

        if (path.Equals("/api/precificar", StringComparison.OrdinalIgnoreCase))
        {
            var dataBase = ParseDate(query.GetValueOrDefault("data_base")) ?? DateOnly.FromDateTime(DateTime.Today);
            PricingResult result;
            if (!string.IsNullOrWhiteSpace(query.GetValueOrDefault("taxa")))
                result = calc.PriceFromRate(dataBase, ParseDecimal(query["taxa"]));
            else if (!string.IsNullOrWhiteSpace(query.GetValueOrDefault("pu")))
                result = calc.RateFromPrice(dataBase, ParseDecimal(query["pu"]));
            else
            {
                await WriteTcpJson(stream, 400, new { erro = "Informe taxa ou pu." });
                return;
            }

            calc.SavePricing(result);
            await WriteTcpJson(stream, 200, result);
            return;
        }

        await WriteTcpJson(stream, 404, new { erro = "Endpoint nao encontrado." });
    }
    catch (Exception ex)
    {
        await WriteTcpJson(stream, 500, new { erro = ex.Message });
    }
}

DateOnly? ParseDate(string? value) =>
    DateOnly.TryParseExact(value, "yyyy-MM-dd", culture, DateTimeStyles.None, out var d) ? d : null;

decimal ParseDecimal(string value) =>
    decimal.Parse(value.Replace(',', '.'), NumberStyles.Number, culture);

Dictionary<string, string> ParseQuery(string query)
{
    var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    foreach (var part in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
    {
        var kv = part.Split('=', 2);
        var key = Uri.UnescapeDataString(kv[0]);
        var value = kv.Length > 1 ? Uri.UnescapeDataString(kv[1]) : "";
        result[key] = value;
    }
    return result;
}

void AddCors(HttpListenerResponse res)
{
    res.Headers["Access-Control-Allow-Origin"] = "*";
    res.Headers["Access-Control-Allow-Methods"] = "GET, OPTIONS";
    res.Headers["Access-Control-Allow-Headers"] = "Content-Type";
}

async Task WriteJson(HttpListenerResponse res, int status, object payload)
{
    AddCors(res);
    res.StatusCode = status;
    res.ContentType = "application/json; charset=utf-8";
    var json = JsonSerializer.Serialize(payload, new JsonSerializerOptions
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    });
    var bytes = Encoding.UTF8.GetBytes(json);
    res.ContentLength64 = bytes.Length;
    await res.OutputStream.WriteAsync(bytes);
    res.Close();
}

async Task WriteTcpJson(NetworkStream stream, int status, object payload)
{
    var json = JsonSerializer.Serialize(payload, new JsonSerializerOptions
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    });
    await WriteTcp(stream, status, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(json));
}

async Task WriteTcpFile(NetworkStream stream, string file, string contentType)
{
    if (!File.Exists(file))
    {
        await WriteTcpJson(stream, 404, new { erro = $"Arquivo nao encontrado: {Path.GetFileName(file)}" });
        return;
    }

    await WriteTcp(stream, 200, contentType, await File.ReadAllBytesAsync(file));
}

async Task WriteTcp(NetworkStream stream, int status, string contentType, byte[] body)
{
    var reason = status == 200 ? "OK" : status == 204 ? "No Content" : status == 400 ? "Bad Request" : status == 404 ? "Not Found" : "Internal Server Error";
    var header = $"HTTP/1.1 {status} {reason}\r\nContent-Type: {contentType}\r\nContent-Length: {body.Length}\r\nAccess-Control-Allow-Origin: *\r\nConnection: close\r\n\r\n";
    var headerBytes = Encoding.ASCII.GetBytes(header);
    await stream.WriteAsync(headerBytes);
    await stream.WriteAsync(body);
}

async Task WriteFile(HttpListenerResponse res, string file, string contentType)
{
    AddCors(res);
    if (!File.Exists(file))
    {
        await WriteJson(res, 404, new { erro = $"Arquivo nao encontrado: {Path.GetFileName(file)}" });
        return;
    }

    var bytes = await File.ReadAllBytesAsync(file);
    res.StatusCode = 200;
    res.ContentType = contentType;
    res.ContentLength64 = bytes.Length;
    await res.OutputStream.WriteAsync(bytes);
    res.Close();
}

public sealed class CriEngine
{
    private readonly string _dbPath;
    private readonly string _dataDir;
    private readonly BusinessCalendar _calendar;
    private readonly List<IpcaPoint> _ipca = new();
    private readonly Dictionary<DateOnly, decimal> _tai = new();
    private readonly Dictionary<DateOnly, decimal> _extraordinarias = new();

    private static readonly DateOnly IssueDate = new(2024, 6, 7);
    private static readonly DateOnly FirstAnniversary = new(2024, 6, 15);
    private static readonly DateOnly MaturityDate = new(2041, 6, 18);
    private const decimal InitialVnu = 1000m;
    private const decimal Coupon = 0.09m;
    private const int Quantity = 183000;
    private const string PricingMode = "RealCurveMode";

    public CriEngine(string dbPath, string dataDir)
    {
        _dbPath = dbPath;
        _dataDir = dataDir;
        _calendar = new BusinessCalendar(Path.Combine(dataDir, "feriados_anbima.csv"));
    }

    public void Initialize()
    {
        Directory.CreateDirectory(_dataDir);
        LoadIpca();
        LoadTai();
        LoadExtraordinarias();
        CreateDatabase();
        SeedDatabase();
    }

    public object Status(string version, int port)
    {
        var lastIpca = _ipca.OrderBy(x => x.Month).LastOrDefault();
        return new
        {
            version,
            porta = port,
            codigo = "24E2453531",
            emissora = "Canal Companhia de Securitizacao",
            devedora = "FGR Incorporacoes S.A.",
            database = _dbPath,
            dataDir = _dataDir,
            ipcaUltimoMes = lastIpca?.Month.ToString("yyyy-MM"),
            ipcaUltimoValorMensal = lastIpca?.MonthlyRate,
            taiCarregado = _tai.Count > 0,
            taiPeriodos = _tai.Count,
            taiSomaPercentual = _tai.Values.Sum(),
            extraordinariasCarregadas = _extraordinarias.Count,
            alertaCashSweep = "Cash Sweep nao modelado no fluxo base; eventos extraordinarios antecipam amortizacao e reduzem duration."
        };
    }

    public FlowResponse BuildFlow(DateOnly dataBase)
    {
        return BuildFlow(dataBase, Coupon);
    }

    public FlowResponse BuildFlow(DateOnly dataBase, decimal discountRate)
    {
        var rows = BuildAllRows(dataBase, discountRate);
        return new FlowResponse(dataBase, rows);
    }

    public PricingResult PriceFromRate(DateOnly dataBase, decimal annualRate)
    {
        var flow = BuildAllRows(dataBase, annualRate);
        var pu = 0m;
        var weighted = 0m;
        var convexity = 0m;
        foreach (var row in flow)
        {
            if (row.AnniversaryDate <= dataBase) continue;

            var dct = row.AnniversaryDate.DayNumber - dataBase.DayNumber;
            if (dct <= 0) continue;
            var t = dct / 365m;
            var pv = row.MtmCashflow;
            pu += pv;
            weighted += pv * t;
            convexity += pv * t * (t + 1m);
        }

        var puPar = CalculatePuPar(flow, dataBase);
        var futureRows = flow.Where(x => x.AnniversaryDate > dataBase).ToList();
        var firstFuture = futureRows.FirstOrDefault();
        var dataBaseAccrual = CalculateDataBaseAccrualInfo(dataBase, flow);
        var puParTeorico = dataBaseAccrual.VnaDataBase * dataBaseAccrual.RealAccrualFactorToDataBase;
        var duration = pu == 0m ? 0m : weighted / pu;
        var conv = pu == 0m ? 0m : convexity / (pu * Pow(1m + annualRate, 2m));
        return new PricingResult(
            dataBase,
            PricingMode,
            annualRate,
            pu,
            puPar,
            dataBaseAccrual.VnaDataBase,
            duration,
            conv,
            "sum_dynamic_real_curve_par_cashflows",
            futureRows.Count,
            firstFuture?.AnniversaryDate,
            firstFuture?.ParCashflow ?? 0m,
            firstFuture?.DiscountFactorPar ?? 0m,
            dataBaseAccrual.LastAnniversaryDate,
            dataBaseAccrual.NextAnniversaryDate,
            dataBaseAccrual.DaysFromLastAnniversaryToDataBase,
            dataBaseAccrual.DaysInCurrentIpcaPeriod,
            dataBaseAccrual.VnaAfterLastAnniversary,
            dataBaseAccrual.IpcaMonthUsedForDataBaseAccrual,
            dataBaseAccrual.IpcaRateUsedForDataBaseAccrual,
            dataBaseAccrual.IpcaProRataFactorToDataBase,
            dataBaseAccrual.VnaDataBase,
            dataBaseAccrual.RealAccrualFactorToDataBase,
            puParTeorico,
            puPar,
            puPar - puParTeorico,
            flow);
    }

    public PricingResult RateFromPrice(DateOnly dataBase, decimal targetPu)
    {
        decimal rate = 0.09m;
        for (var i = 0; i < 200; i++)
        {
            var value = PriceFromRate(dataBase, rate).Pu - targetPu;
            if (Math.Abs(value) < 0.00000001m) break;
            var bump = 0.000001m;
            var derivative = (PriceFromRate(dataBase, rate + bump).Pu - PriceFromRate(dataBase, rate - bump).Pu) / (2m * bump);
            if (derivative == 0m) break;
            rate -= value / derivative;
            if (rate <= -0.99m) rate = -0.99m;
        }

        var result = PriceFromRate(dataBase, rate);
        return result with { Pu = targetPu, TaxaRealAa = rate };
    }

    public void SavePricing(PricingResult result)
    {
        using var con = new SqliteConnection($"Data Source={_dbPath}");
        con.Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = """
            insert into precificacoes(data_base, modo, taxa_real_aa, pu, vnu, duration, convexidade, criado_em)
            values ($data_base, $modo, $taxa, $pu, $vnu, $duration, $convexidade, $criado_em)
            """;
        cmd.Parameters.AddWithValue("$data_base", result.DataBase.ToString("yyyy-MM-dd"));
        cmd.Parameters.AddWithValue("$modo", result.Mode);
        cmd.Parameters.AddWithValue("$taxa", result.TaxaRealAa);
        cmd.Parameters.AddWithValue("$pu", result.Pu);
        cmd.Parameters.AddWithValue("$vnu", result.Vnu);
        cmd.Parameters.AddWithValue("$duration", result.Duration);
        cmd.Parameters.AddWithValue("$convexidade", result.Convexidade);
        cmd.Parameters.AddWithValue("$criado_em", DateTimeOffset.Now.ToString("O"));
        cmd.ExecuteNonQuery();
    }

    private List<FlowRow> BuildAllRows(DateOnly dataBase, decimal discountRate)
    {
        var rows = new List<FlowRow>();
        var previousAnniversary = IssueDate;
        var vne = InitialVnu;
        var cumulativeC = 1.0m;
        var realVna = InitialVnu;
        var realVne = InitialVnu;
        var inRealProjection = false;

        foreach (var anniversaryDate in AnniversaryDates())
        {
            var cashflowStartDate = previousAnniversary;
            var paymentDate = _calendar.NextBusinessDay(anniversaryDate);
            var periodDays = Math.Max(1, anniversaryDate.DayNumber - previousAnniversary.DayNumber);
            var interestFactor = Pow(1m + Coupon, periodDays / 365m) - 1m;
            var tai = _tai.TryGetValue(paymentDate, out var p) ? p : 0m;
            var isFuture = anniversaryDate > dataBase;

            if (isFuture && !inRealProjection)
            {
                var vnaAfterLastAnniversary = rows.Count == 0 ? InitialVnu : rows[^1].VnaAfter;
                var accrual = BuildDataBaseAccrual(
                    dataBase,
                    previousAnniversary,
                    anniversaryDate,
                    vnaAfterLastAnniversary);
                realVna = accrual.VnaDataBase;
                realVne = realVna;
                inRealProjection = true;
            }

            decimal exportedVne;
            decimal cTruncated;
            decimal vnaAtualizado;

            if (isFuture)
            {
                exportedVne = realVne;
                cTruncated = 1m;
                vnaAtualizado = realVna;
            }
            else
            {
                var ipcaFactor = InflationFactorForPayment(anniversaryDate, previousAnniversary, periodDays);
                cumulativeC *= ipcaFactor;
                cTruncated = Math.Truncate(cumulativeC * 100000000m) / 100000000m;
                exportedVne = vne;
                vnaAtualizado = Math.Round(vne * cTruncated, 8);
            }

            var juros = vnaAtualizado * interestFactor;

            decimal amortOrdinaria;
            decimal amortExtraordinaria;
            decimal total;
            decimal finalVna;

            if (anniversaryDate == FirstAnniversary)
            {
                amortOrdinaria = 0m;
                amortExtraordinaria = 0m;
                total = 0m;
            }
            else
            {
                amortOrdinaria = Math.Min(vnaAtualizado, vnaAtualizado * tai);
                amortExtraordinaria = isFuture
                    ? 0m
                    : (_extraordinarias.TryGetValue(paymentDate, out var extra) ? extra : 0m);
                amortExtraordinaria = Math.Min(amortExtraordinaria, Math.Max(0m, vnaAtualizado - amortOrdinaria));
                total = juros + amortOrdinaria + amortExtraordinaria;
            }

            finalVna = Math.Max(0m, vnaAtualizado - amortOrdinaria - amortExtraordinaria + (anniversaryDate == FirstAnniversary ? juros : 0m));
            bool isPast = anniversaryDate <= dataBase;
            var grossCashflow = anniversaryDate == FirstAnniversary ? 0m : total;
            var dct = Math.Max(0, anniversaryDate.DayNumber - dataBase.DayNumber);
            var t = dct / 365m;
            var discountFactorPar = isPast || dct == 0 ? 0m : Pow(1m + Coupon, t);
            var discountFactorMtm = isPast || dct == 0 ? 0m : Pow(1m + discountRate, t);
            var parCashflow = discountFactorPar == 0m ? 0m : grossCashflow / discountFactorPar;
            var mtmCashflow = discountFactorMtm == 0m ? 0m : grossCashflow / discountFactorMtm;

            rows.Add(new FlowRow(
                cashflowStartDate,
                anniversaryDate,
                paymentDate,
                periodDays,
                Round(exportedVne),
                cTruncated,
                Round(vnaAtualizado),
                interestFactor,
                discountFactorPar,
                discountFactorMtm,
                tai,
                Round(juros),
                Round(amortOrdinaria),
                Round(amortExtraordinaria),
                Round(juros),
                Round(amortOrdinaria),
                Round(amortExtraordinaria),
                Round(grossCashflow),
                Round(parCashflow),
                Round(mtmCashflow),
                Round(finalVna),
                isPast));

            if (isFuture)
            {
                realVna = finalVna;
                realVne = finalVna;
            }
            else
            {
                vne = cTruncated == 0m
                    ? 0m
                    : Math.Truncate((finalVna / cTruncated) * 100000000m) / 100000000m;
            }
            previousAnniversary = anniversaryDate;
        }

        return rows;
    }

    private static decimal CalculatePuPar(IEnumerable<FlowRow> rows, DateOnly dataBase) =>
        rows
            .Where(x => x.AnniversaryDate > dataBase)
            .Sum(x => x.ParCashflow);

    private DataBaseAccrualInfo CalculateDataBaseAccrualInfo(DateOnly dataBase, List<FlowRow> rows)
    {
        var lastRow = rows.LastOrDefault(x => x.AnniversaryDate <= dataBase);
        var firstFuture = rows.FirstOrDefault(x => x.AnniversaryDate > dataBase);
        var lastAnniversaryDate = lastRow?.AnniversaryDate ?? IssueDate;
        var nextAnniversaryDate = firstFuture?.AnniversaryDate ?? lastAnniversaryDate;
        var vnaAfterLastAnniversary = lastRow?.VnaAfter ?? InitialVnu;
        return BuildDataBaseAccrual(dataBase, lastAnniversaryDate, nextAnniversaryDate, vnaAfterLastAnniversary);
    }

    private DataBaseAccrualInfo BuildDataBaseAccrual(
        DateOnly dataBase,
        DateOnly lastAnniversaryDate,
        DateOnly nextAnniversaryDate,
        decimal vnaAfterLastAnniversary)
    {
        var daysFromLast = Math.Max(0, dataBase.DayNumber - lastAnniversaryDate.DayNumber);
        var daysInPeriod = Math.Max(1, nextAnniversaryDate.DayNumber - lastAnniversaryDate.DayNumber);
        var refMonth = nextAnniversaryDate.AddMonths(-2);
        var refMonthStart = new DateOnly(refMonth.Year, refMonth.Month, 1);
        var ipca = _ipca.FirstOrDefault(x => x.Month == refMonthStart)?.MonthlyRate ?? 0m;
        ipca = Math.Max(0m, ipca);
        var ipcaFactor = daysFromLast == 0
            ? 1m
            : Pow(1m + ipca, daysFromLast / (decimal)daysInPeriod);
        var vnaDataBase = Math.Round(vnaAfterLastAnniversary * ipcaFactor, 8);
        var realAccrualFactor = daysFromLast == 0
            ? 1m
            : Pow(1m + Coupon, daysFromLast / 365m);

        return new DataBaseAccrualInfo(
            lastAnniversaryDate,
            nextAnniversaryDate,
            daysFromLast,
            daysInPeriod,
            vnaAfterLastAnniversary,
            refMonthStart,
            ipca,
            ipcaFactor,
            vnaDataBase,
            realAccrualFactor);
    }

    private decimal CurrentVnu(DateOnly dataBase)
    {
        var all = BuildAllRows(dataBase, Coupon);
        var last = all.LastOrDefault(x => x.IsPast);
        return last?.VnaAfter ?? InitialVnu;
    }

    private IEnumerable<DateOnly> AnniversaryDates()
    {
        var dates = new List<DateOnly>();
        var d = FirstAnniversary;
        var end = new DateOnly(MaturityDate.Year, MaturityDate.Month, 15);
        while (d <= end)
        {
            dates.Add(d);
            d = d.AddMonths(1);
        }
        return dates.Distinct().OrderBy(x => x);
    }

    private decimal InflationFactorForPayment(DateOnly currentAnniversary, DateOnly previousAnniversary, int periodDays)
    {
        var refMonth = currentAnniversary.AddMonths(-2);
        var refMonthStart = new DateOnly(refMonth.Year, refMonth.Month, 1);

        var ipca = _ipca.FirstOrDefault(x => x.Month == refMonthStart)?.MonthlyRate ?? 0m;
        ipca = Math.Max(0m, ipca);

        var dcp = (decimal)periodDays;
        var dct = currentAnniversary == FirstAnniversary
            ? 31m
            : (decimal)(currentAnniversary.DayNumber - previousAnniversary.DayNumber);

        return Pow(1m + ipca, dcp / dct);
    }

    private void LoadIpca()
    {
        var file = Path.Combine(_dataDir, "ipca_seed.csv");
        if (!File.Exists(file))
        {
            _ipca.Add(new IpcaPoint(new DateOnly(2024, 1, 1), 0.0038m, "seed"));
            return;
        }

        foreach (var line in File.ReadAllLines(file).Skip(1))
        {
            var p = line.Split(';');
            if (p.Length < 3) continue;
            _ipca.Add(new IpcaPoint(DateOnly.ParseExact(p[0] + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture),
                decimal.Parse(p[1], CultureInfo.InvariantCulture), p[2]));
        }
    }

    private void LoadTai()
    {
        var file = Path.Combine(_dataDir, "tai_schedule.csv");
        if (File.Exists(file))
        {
            foreach (var line in File.ReadAllLines(file).Skip(1))
            {
                var p = line.Split(';');
                if (p.Length < 2 || string.IsNullOrWhiteSpace(p[0])) continue;
                var rawDate = DateOnly.ParseExact(p[0], "yyyy-MM-dd", CultureInfo.InvariantCulture);
                _tai[_calendar.NextBusinessDay(rawDate)] = decimal.Parse(p[1], CultureInfo.InvariantCulture);
            }
        }

        if (_tai.Count == 0)
        {
            var firstAdjusted = _calendar.NextBusinessDay(FirstAnniversary);
            var dates = AnniversaryDates().Select(x => _calendar.NextBusinessDay(x)).Where(x => x != firstAdjusted).ToList();
            var equal = 1m / dates.Count;
            _tai[firstAdjusted] = 0m;
            foreach (var d in dates) _tai[d] = equal;
        }
    }

    private void LoadExtraordinarias()
    {
        var file = Path.Combine(_dataDir, "extraordinarias.csv");
        if (!File.Exists(file))
            return;

        foreach (var line in File.ReadAllLines(file).Skip(1))
        {
            var p = line.Split(';');
            if (p.Length < 2 || string.IsNullOrWhiteSpace(p[0])) continue;
            var date = DateOnly.ParseExact(p[0].Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture);
            _extraordinarias[date] = decimal.Parse(p[1].Trim(), CultureInfo.InvariantCulture);
        }
    }

    private void CreateDatabase()
    {
        using var con = new SqliteConnection($"Data Source={_dbPath}");
        con.Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = """
            drop table if exists emissao;
            drop table if exists fluxo;
            create table if not exists ipca (
                mes text primary key,
                taxa_mensal real not null,
                fonte text not null
            );
            create table if not exists emissao (
                codigo text primary key,
                emissora text,
                devedora text,
                data_emissao text,
                vencimento text,
                vnu_inicial real,
                quantidade integer,
                cupom_real_aa real
            );
            create table if not exists fluxo (
                data_pagamento text primary key,
                data_aniversario text not null,
                dias_periodo integer,
                vna_atualizado real,
                tai real,
                juros real,
                amortizacao real,
                amortizacao_extraordinaria real,
                fluxo_total real,
                vna_apos real
            );
            create table if not exists precificacoes (
                id integer primary key autoincrement,
                data_base text,
                modo text,
                taxa_real_aa real,
                pu real,
                vnu real,
                duration real,
                convexidade real,
                criado_em text
            );
            """;
        cmd.ExecuteNonQuery();
        EnsureFluxoSchema(con);
    }

    private static void EnsureFluxoSchema(SqliteConnection con)
    {
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var cmd = con.CreateCommand())
        {
            cmd.CommandText = "pragma table_info(fluxo)";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                columns.Add(reader.GetString(1));
        }

        if (!columns.Contains("amortizacao_extraordinaria"))
        {
            using var alter = con.CreateCommand();
            alter.CommandText = "alter table fluxo add column amortizacao_extraordinaria real not null default 0";
            alter.ExecuteNonQuery();
        }
    }

    private void SeedDatabase()
    {
        using var con = new SqliteConnection($"Data Source={_dbPath}");
        con.Open();
        using var tx = con.BeginTransaction();
        Execute(con, "delete from ipca");
        Execute(con, "delete from emissao");
        Execute(con, "delete from fluxo");
        foreach (var x in _ipca)
            Execute(con, "insert into ipca values ($m,$t,$f)", ("$m", x.Month.ToString("yyyy-MM")), ("$t", x.MonthlyRate), ("$f", x.Source));
        Execute(con, "insert into emissao values ($c,$e,$d,$de,$v,$vnu,$q,$cupom)",
            ("$c", "24E2453531"), ("$e", "Canal Companhia de Securitizacao"), ("$d", "FGR Incorporacoes S.A."),
            ("$de", IssueDate.ToString("yyyy-MM-dd")), ("$v", MaturityDate.ToString("yyyy-MM-dd")),
            ("$vnu", InitialVnu), ("$q", Quantity), ("$cupom", Coupon));
        foreach (var r in BuildAllRows(IssueDate, Coupon))
            Execute(con, "insert into fluxo values ($dt,$da,$dias,$vna,$tai,$j,$a,$ae,$f,$vf)",
                ("$dt", r.PaymentDate.ToString("yyyy-MM-dd")), ("$da", r.AnniversaryDate.ToString("yyyy-MM-dd")), 
                ("$dias", r.PeriodDays), ("$vna", r.VnaUpdated),
                ("$tai", r.Tai), ("$j", r.Interest), ("$a", r.Amortization), ("$ae", r.ExtraordinaryAmortization),
                ("$f", r.TotalCashFlow), ("$vf", r.VnaAfter));
        tx.Commit();
    }

    private static void Execute(SqliteConnection con, string sql, params (string Name, object Value)[] args)
    {
        using var cmd = con.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in args) cmd.Parameters.AddWithValue(name, value);
        cmd.ExecuteNonQuery();
    }

    private static decimal Pow(decimal value, decimal exponent) =>
        (decimal)Math.Pow((double)value, (double)exponent);

    private static decimal Round(decimal value) => Math.Round(value, 8, MidpointRounding.AwayFromZero);
}

public sealed class BusinessCalendar
{
    private readonly HashSet<DateOnly> _holidays = new();

    public BusinessCalendar(string holidayFile)
    {
        if (!File.Exists(holidayFile))
            return;

        foreach (var line in File.ReadLines(holidayFile).Skip(1))
        {
            var value = line.Split(';', ',')[0].Trim();
            if (DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                _holidays.Add(date);
            else if (DateOnly.TryParseExact(value, "dd/MM/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var brDate))
                _holidays.Add(brDate);
        }
    }

    public DateOnly NextBusinessDay(DateOnly date)
    {
        while (!IsBusinessDay(date)) date = date.AddDays(1);
        return date;
    }

    public bool IsBusinessDay(DateOnly date)
    {
        var dt = date.ToDateTime(TimeOnly.MinValue);
        if (dt.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) return false;
        return !_holidays.Contains(date);
    }
}

public sealed record IpcaPoint(DateOnly Month, decimal MonthlyRate, string Source);
public sealed record DataBaseAccrualInfo(
    DateOnly LastAnniversaryDate,
    DateOnly NextAnniversaryDate,
    int DaysFromLastAnniversaryToDataBase,
    int DaysInCurrentIpcaPeriod,
    decimal VnaAfterLastAnniversary,
    DateOnly IpcaMonthUsedForDataBaseAccrual,
    decimal IpcaRateUsedForDataBaseAccrual,
    decimal IpcaProRataFactorToDataBase,
    decimal VnaDataBase,
    decimal RealAccrualFactorToDataBase);
public sealed record FlowRow(
    DateOnly CashflowStartDate,
    DateOnly AnniversaryDate,
    DateOnly PaymentDate,
    int PeriodDays,
    decimal Vne,
    decimal CumulativeC,
    decimal VnaUpdated,
    decimal InterestFactor,
    decimal DiscountFactorPar,
    decimal DiscountFactorMtm,
    decimal Tai,
    decimal Interest,
    decimal Amortization,
    decimal ExtraordinaryAmortization,
    decimal PuInterest,
    decimal PuAmortization,
    decimal PuExtraordinary,
    decimal TotalCashFlow,
    decimal ParCashflow,
    decimal MtmCashflow,
    decimal VnaAfter,
    bool IsPast);
public sealed record FlowResponse(DateOnly DataBase, List<FlowRow> Rows);
public sealed record PricingResult(
    DateOnly DataBase,
    string Mode,
    decimal TaxaRealAa,
    decimal Pu,
    decimal PuPar,
    decimal Vnu,
    decimal Duration,
    decimal Convexidade,
    string PuParSource,
    int FutureCashflowCount,
    DateOnly? FirstFutureAnniversaryDate,
    decimal FirstFutureParCashflow,
    decimal FirstFutureDiscountFactorPar,
    DateOnly LastAnniversaryDate,
    DateOnly NextAnniversaryDate,
    int DaysFromLastAnniversaryToDataBase,
    int DaysInCurrentIpcaPeriod,
    decimal VnaAfterLastAnniversary,
    DateOnly IpcaMonthUsedForDataBaseAccrual,
    decimal IpcaRateUsedForDataBaseAccrual,
    decimal IpcaProRataFactorToDataBase,
    decimal VnaDataBase,
    decimal RealAccrualFactorToDataBase,
    decimal PuParTeoricoDataBase,
    decimal PuParByCashflow,
    decimal PuParDifference,
    List<FlowRow> Fluxo);
