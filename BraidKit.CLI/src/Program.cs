using System.CommandLine;
using System.Text;
using BraidKit.Core.DataSource;

Console.OutputEncoding = Encoding.UTF8;

var rootCmd = new RootCommand("BraidKit — genetic sequence analysis toolkit");

// --- search-seq ---
var searchCmd = new Command("search-seq", "Search sequence databases");
var searchDbArg = new Argument<string>("database") { Description = "Database: ncbi, ensembl, uniprot" };
var searchQueryArg = new Argument<string>("query") { Description = "Search query (gene name, accession, etc.)" };
var searchMaxOpt = new Option<int>("--max", "-m") { DefaultValueFactory = _ => 20, Description = "Maximum results" };
var searchOrgOpt = new Option<string?>("--organism", "-o") { Description = "Organism filter (e.g. human, mouse)" };
searchCmd.Arguments.Add(searchDbArg);
searchCmd.Arguments.Add(searchQueryArg);
searchCmd.Options.Add(searchMaxOpt);
searchCmd.Options.Add(searchOrgOpt);
searchCmd.SetAction(async (parseResult, token) =>
{
    var db = parseResult.GetValue(searchDbArg)!;
    var query = parseResult.GetValue(searchQueryArg)!;
    var max = parseResult.GetValue(searchMaxOpt);
    var org = parseResult.GetValue(searchOrgOpt);

    var service = CreateService(db);
    if (service is null)
    {
        Console.Error.WriteLine($"Unsupported database: {db}. Supported: ncbi, ensembl, uniprot");
        return;
    }

    var result = await service.SearchAsync(new SeqSearchRequest
    {
        Query = query,
        Database = db,
        MaxResults = max,
        Organism = org,
    });

    if (result.Records.Count == 0)
    {
        Console.Error.WriteLine("No results found.");
        return;
    }

    Console.WriteLine($"Found {result.TotalCount} results (showing {result.Records.Count})\n");
    for (int i = 0; i < result.Records.Count; i++)
    {
        var r = result.Records[i];
        Console.WriteLine($"{i + 1}. {r.Accession}");
        if (r.Name is not null) Console.WriteLine($"   Name:     {r.Name}");
        if (r.Organism is not null) Console.WriteLine($"   Organism: {r.Organism}");
        if (r.SequenceType is not null) Console.WriteLine($"   Type:     {r.SequenceType}");
        Console.WriteLine($"   Length:   {r.Length:N0} bp/aa");
        if (r.Url is not null) Console.WriteLine($"   URL:      {r.Url}");
        Console.WriteLine();
    }
});
rootCmd.Subcommands.Add(searchCmd);

// --- fetch-seq ---
var fetchCmd = new Command("fetch-seq", "Download sequence by accession");
var fetchDbArg = new Argument<string>("database") { Description = "Database: ncbi, ensembl, uniprot" };
var fetchIdArg = new Argument<string>("id") { Description = "Accession ID (e.g. NM_001256799, P04637)" };
var fetchDirArg = new Argument<string>("output-dir") { Description = "Directory to save FASTA file" };
fetchCmd.Arguments.Add(fetchDbArg);
fetchCmd.Arguments.Add(fetchIdArg);
fetchCmd.Arguments.Add(fetchDirArg);
fetchCmd.SetAction(async (parseResult, token) =>
{
    var db = parseResult.GetValue(fetchDbArg)!;
    var id = parseResult.GetValue(fetchIdArg)!;
    var dir = parseResult.GetValue(fetchDirArg)!;

    var service = CreateService(db);
    if (service is null)
    {
        Console.Error.WriteLine($"Unsupported database: {db}. Supported: ncbi, ensembl, uniprot");
        return;
    }

    if (!Directory.Exists(dir))
    {
        Console.Error.WriteLine($"Directory not found: {dir}");
        return;
    }

    SeqRecord? record;
    try
    {
        record = await service.FetchSequenceAsync(id);
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"Error: {ex.Message}");
        return;
    }

    if (record is null || record.Sequence is null)
    {
        Console.Error.WriteLine($"Sequence not found: {id}");
        return;
    }

    var filename = $"{SanitizeFilename(record.Accession)}.fasta";
    var path = Path.Combine(dir, filename);

    using var writer = new StreamWriter(path);
    writer.WriteLine($">{record.Accession} {record.Name ?? ""} [{record.Organism ?? ""}]");
    WriteFastaLines(writer, record.Sequence);

    Console.WriteLine($"Saved: {path} ({record.Sequence.Length:N0} bp/aa)");
});
rootCmd.Subcommands.Add(fetchCmd);

// --- databases ---
var dbCmd = new Command("databases", "List supported sequence databases");
dbCmd.SetAction(_ =>
{
    Console.WriteLine("Supported databases:");
    Console.WriteLine("  ncbi     NCBI GenBank — nucleotide and protein sequences");
    Console.WriteLine("  ensembl  Ensembl — genome sequences, transcripts, gene annotations");
    Console.WriteLine("  uniprot  UniProt — protein sequences, functional annotations");
});
rootCmd.Subcommands.Add(dbCmd);

// --- helpers ---
static ISequenceService? CreateService(string db)
{
    return db.ToLowerInvariant() switch
    {
        "ncbi" => new NcbiService(new HttpClient()),
        "ensembl" => new EnsemblService(new HttpClient()),
        "uniprot" => new UniProtService(new HttpClient()),
        _ => null,
    };
}

static void WriteFastaLines(StreamWriter writer, string seq, int lineLen = 70)
{
    for (int i = 0; i < seq.Length; i += lineLen)
    {
        var len = Math.Min(lineLen, seq.Length - i);
        writer.WriteLine(seq.AsSpan(i, len));
    }
}

static string SanitizeFilename(string accession)
{
    var chars = accession.ToCharArray();
    for (int i = 0; i < chars.Length; i++)
    {
        if (Path.GetInvalidFileNameChars().Contains(chars[i]))
            chars[i] = '_';
    }
    return new string(chars);
}

try
{
    var parseResult = rootCmd.Parse(args);
    return await parseResult.InvokeAsync();
}
catch (Exception ex)
{
    Console.Error.WriteLine($"Error: {ex.Message}");
    return 1;
}
