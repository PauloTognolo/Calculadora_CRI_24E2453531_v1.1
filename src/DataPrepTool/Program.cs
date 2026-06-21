using System.Globalization;
using System.Text;
using System.Net.Http;
using System.Text.Json;
using System.Linq;
using System.Collections.Generic;

const decimal Epsilon = 0.000001m;
var culture = CultureInfo.InvariantCulture;
var dataDir = ProjectPaths.GetDataDirectory();
var historicoFile = Path.Combine(dataDir, "historico_agente_fiduciario.csv");
var taiFile = Path.Combine(dataDir, "tai_schedule.csv");
var outputFile = Path.Combine(dataDir, "extraordinarias.csv");
var holidaysFile = Path.Combine(dataDir, "feriados_anbima.csv");
var ipcaFile = Path.Combine(dataDir, "ipca_seed.csv");

Console.WriteLine("DataPrepTool - CRI 24E2453531");
Console.WriteLine($"Data dir: {dataDir}");

if (args.Length > 0 && args[0] == "update-ipca")
{
    await UpdateIpcaAsync(ipcaFile);
    return;
}

if (!File.Exists(historicoFile))
{
    Console.Error.WriteLine($"Arquivo nao encontrado: {historicoFile}");
    Environment.Exit(1);
}

var calendar = new BusinessCalendar(holidaysFile);
var taiByDate = LoadTaiSchedule(taiFile, calendar);
var extraordinarias = new List<(DateOnly Date, decimal Amount)>();

foreach (var row in ReadHistorico(historicoFile))
{
    if (row.AmortizacaoTotal <= 0m)
        continue;

    var paymentDate = calendar.NextBusinessDay(row.Date);
    var tai = taiByDate.TryGetValue(paymentDate, out var rate) ? rate : 0m;
    var amortOrdinaria = row.ValorNominal * tai;
    var amortExtra = row.AmortizacaoTotal - amortOrdinaria;

    if (amortExtra < Epsilon)
        continue;

    extraordinarias.Add((paymentDate, amortExtra));
}

var sb = new StringBuilder();
sb.AppendLine("date;amortizacao_extraordinaria");
foreach (var (date, amount) in extraordinarias.OrderBy(x => x.Date))
    sb.AppendLine($"{date:yyyy-MM-dd};{amount.ToString(culture)}");

File.WriteAllText(outputFile, sb.ToString(), Encoding.UTF8);
Console.WriteLine($"Exportadas {extraordinarias.Count} amortizacoes extraordinarias para {outputFile}");

async Task UpdateIpcaAsync(string ipcaFile)
{
    Console.WriteLine("Atualizando IPCA via SGS e Focus...");
    using var client = new HttpClient();
    
    // Passo A: SGS
    Console.WriteLine("Buscando dados do SGS...");
    var sgsJson = await client.GetStringAsync("https://api.bcb.gov.br/dados/serie/bcdata.sgs.433/dados?formato=json&dataInicial=01/03/2024");
    var sgsData = JsonSerializer.Deserialize<SgsItem[]>(sgsJson, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
    
    var ipcaDict = new Dictionary<string, (decimal Rate, string Source)>();
    foreach (var item in sgsData ?? Array.Empty<SgsItem>())
    {
        var d = DateOnly.ParseExact(item.Data, "dd/MM/yyyy", CultureInfo.InvariantCulture);
        var r = decimal.Parse(item.Valor, CultureInfo.InvariantCulture) / 100m;
        ipcaDict[d.ToString("yyyy-MM")] = (r, "SGS_433");
    }
    
    var lastSgsMonthStr = ipcaDict.Keys.OrderBy(x => x).LastOrDefault();
    if (string.IsNullOrEmpty(lastSgsMonthStr))
    {
        Console.WriteLine("Falha ao obter SGS.");
        return;
    }
    
    // Passo B: Focus
    Console.WriteLine("Buscando dados do Focus...");
    var focusUrl = "https://olinda.bcb.gov.br/olinda/servico/Expectativas/versao/v1/odata/ExpectativaMercadoMensais?$filter=Indicador eq 'IPCA' and baseCalculo eq 0&$orderby=Data desc&$top=100&$format=json";
    var focusJson = await client.GetStringAsync(focusUrl);
    var focusResponse = JsonSerializer.Deserialize<FocusResponse>(focusJson, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
    
    if (focusResponse?.Value != null && focusResponse.Value.Length > 0)
    {
        var mostRecentDate = focusResponse.Value.Max(x => x.Data);
        var filteredFocus = focusResponse.Value.Where(x => x.Data == mostRecentDate).ToList();
        
        foreach (var item in filteredFocus.OrderBy(x => x.DataReferencia))
        {
            var parts = item.DataReferencia.Split('/');
            if (parts.Length == 2)
            {
                var yyyyMM = $"{parts[1]}-{parts[0]}";
                if (string.Compare(yyyyMM, lastSgsMonthStr) > 0)
                {
                    var r = item.Mediana / 100m;
                    ipcaDict[yyyyMM] = (r, "Focus_13522");
                }
            }
        }
    }
    
    // Passo C: Cauda Longa / Extrapolacao ate 2041
    var lastMonthStr = ipcaDict.Keys.OrderBy(x => x).LastOrDefault();
    if (lastMonthStr != null)
    {
        var lastRate = ipcaDict[lastMonthStr].Rate;
        var lastDate = DateOnly.ParseExact(lastMonthStr + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture);
        
        var current = lastDate.AddMonths(1);
        var targetDate = new DateOnly(2041, 12, 1);
        
        while (current <= targetDate)
        {
            ipcaDict[current.ToString("yyyy-MM")] = (lastRate, "Extrapolado");
            current = current.AddMonths(1);
        }
    }
    
    // Passo D: Gravar CSV
    var outputSb = new StringBuilder();
    outputSb.AppendLine("month;monthly_rate;source");
    foreach (var kvp in ipcaDict.OrderBy(x => x.Key))
    {
        outputSb.AppendLine($"{kvp.Key};{kvp.Value.Rate.ToString(CultureInfo.InvariantCulture)};{kvp.Value.Source}");
    }
    
    File.WriteAllText(ipcaFile, outputSb.ToString(), Encoding.UTF8);
    Console.WriteLine($"Atualizacao do IPCA concluida: {ipcaFile} ({ipcaDict.Count} registros gravados).");
}

static Dictionary<DateOnly, decimal> LoadTaiSchedule(string file, BusinessCalendar calendar)
{
    var tai = new Dictionary<DateOnly, decimal>();
    if (!File.Exists(file))
        return tai;

    foreach (var line in File.ReadAllLines(file).Skip(1))
    {
        var parts = line.Split(';');
        if (parts.Length < 2 || string.IsNullOrWhiteSpace(parts[0]))
            continue;

        var rawDate = DateOnly.ParseExact(parts[0].Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture);
        tai[calendar.NextBusinessDay(rawDate)] = decimal.Parse(parts[1].Trim(), CultureInfo.InvariantCulture);
    }

    return tai;
}

static IEnumerable<HistoricoRow> ReadHistorico(string file)
{
    var lines = File.ReadAllLines(file);
    if (lines.Length < 2)
        yield break;

    var headers = lines[0].Split(';').Select(NormalizeHeader).ToArray();

    for (var i = 1; i < lines.Length; i++)
    {
        var line = lines[i];
        if (string.IsNullOrWhiteSpace(line))
            continue;

        var parts = line.Split(';');
        if (parts.Length < 3)
            continue;

        var dateIdx = FindColumn(headers, "data", "date");
        var vnaIdx = FindColumn(headers, "valornominal", "valor nominal", "vna");
        var amortIdx = FindColumn(headers, "amortizacaototal", "amortizacao total", "amortizacao total paga", "amortizacao");

        if (dateIdx < 0 || vnaIdx < 0 || amortIdx < 0)
        {
            dateIdx = 0;
            vnaIdx = 1;
            amortIdx = 2;
        }

        var dateText = parts[dateIdx].Trim();
        if (!TryParseDate(dateText, out var date))
            continue;

        yield return new HistoricoRow(
            date,
            ParseDecimal(parts[vnaIdx]),
            ParseDecimal(parts[amortIdx]));
    }
}

static int FindColumn(string[] headers, params string[] candidates)
{
    for (var i = 0; i < headers.Length; i++)
    {
        if (candidates.Any(c => headers[i] == c))
            return i;
    }

    return -1;
}

static string NormalizeHeader(string header) =>
    header.Trim().ToLowerInvariant()
        .Replace("ã", "a")
        .Replace("á", "a")
        .Replace("â", "a")
        .Replace("ç", "c")
        .Replace("é", "e")
        .Replace("í", "i")
        .Replace("ó", "o")
        .Replace("ú", "u");

static bool TryParseDate(string text, out DateOnly date)
{
    if (DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
        return true;

    if (DateOnly.TryParseExact(text, "dd/MM/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
        return true;

    return DateOnly.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
}

static decimal ParseDecimal(string value) =>
    decimal.Parse(value.Trim().Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture);

sealed record HistoricoRow(DateOnly Date, decimal ValorNominal, decimal AmortizacaoTotal);

sealed class BusinessCalendar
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
        while (!IsBusinessDay(date))
            date = date.AddDays(1);
        return date;
    }

    bool IsBusinessDay(DateOnly date)
    {
        var dt = date.ToDateTime(TimeOnly.MinValue);
        if (dt.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
            return false;
        return !_holidays.Contains(date);
    }
}

sealed class SgsItem { public string Data { get; set; } public string Valor { get; set; } }
sealed class FocusResponse { public FocusItem[] Value { get; set; } }
sealed class FocusItem { public string Data { get; set; } public string DataReferencia { get; set; } public decimal Mediana { get; set; } }
