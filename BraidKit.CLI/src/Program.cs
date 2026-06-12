using System.CommandLine;
using System.Text;
using BraidKit.Core.Analysis;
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

// --- k-mer ---
var kmerCmd = new Command("kmer", "k-mer frequency, entropy, and Zipf analysis");
var kmerFileArg = new Argument<string>("file") { Description = "FASTA/FASTQ file path" };
var kmerMaxNOpt = new Option<int>("--max-n", "-n") { DefaultValueFactory = _ => 6, Description = "Maximum n-gram size" };
kmerCmd.Arguments.Add(kmerFileArg);
kmerCmd.Options.Add(kmerMaxNOpt);
kmerCmd.SetAction(parseResult =>
{
    var file = parseResult.GetValue(kmerFileArg)!;
    var maxN = parseResult.GetValue(kmerMaxNOpt);
    Console.WriteLine(KmerAnalyzer.Analyze(file, maxN));
});
rootCmd.Subcommands.Add(kmerCmd);

// --- entropy ---
var entropyCmd = new Command("entropy", "Sliding window entropy profile");
var entropyFileArg = new Argument<string>("file") { Description = "FASTA/FASTQ file path" };
var entropyWinOpt = new Option<int>("--window", "-w") { DefaultValueFactory = _ => 100, Description = "Window size" };
var entropyStepOpt = new Option<int>("--step", "-s") { DefaultValueFactory = _ => 0, Description = "Step size (0 = auto)" };
var entropyEncOpt = new Option<string>("--encoding", "-e") { DefaultValueFactory = _ => "raw", Description = "Encoding: raw, gc" };
entropyCmd.Arguments.Add(entropyFileArg);
entropyCmd.Options.Add(entropyWinOpt);
entropyCmd.Options.Add(entropyStepOpt);
entropyCmd.Options.Add(entropyEncOpt);
entropyCmd.SetAction(parseResult =>
{
    var file = parseResult.GetValue(entropyFileArg)!;
    var win = parseResult.GetValue(entropyWinOpt);
    var step = parseResult.GetValue(entropyStepOpt);
    var enc = parseResult.GetValue(entropyEncOpt)!;
    Console.WriteLine(EntropyAnalyzer.Analyze(file, win, step, enc));
});
rootCmd.Subcommands.Add(entropyCmd);

// --- autocorr ---
var autocorrCmd = new Command("autocorr", "Autocorrelation and periodicity detection");
var autocorrFileArg = new Argument<string>("file") { Description = "FASTA/FASTQ file path" };
var autocorrLagOpt = new Option<int>("--max-lag", "-l") { DefaultValueFactory = _ => 50, Description = "Maximum lag" };
var autocorrEncOpt = new Option<string>("--encoding", "-e") { DefaultValueFactory = _ => "raw", Description = "Encoding: raw, gc, hydrophobicity" };
autocorrCmd.Arguments.Add(autocorrFileArg);
autocorrCmd.Options.Add(autocorrLagOpt);
autocorrCmd.Options.Add(autocorrEncOpt);
autocorrCmd.SetAction(parseResult =>
{
    var file = parseResult.GetValue(autocorrFileArg)!;
    var lag = parseResult.GetValue(autocorrLagOpt);
    var enc = parseResult.GetValue(autocorrEncOpt)!;
    Console.WriteLine(AutocorrAnalyzer.Analyze(file, lag, enc));
});
rootCmd.Subcommands.Add(autocorrCmd);

// --- run-length ---
var runlenCmd = new Command("run-length", "Run-length analysis (homopolymer detection)");
var runlenFileArg = new Argument<string>("file") { Description = "FASTA/FASTQ file path" };
runlenCmd.Arguments.Add(runlenFileArg);
runlenCmd.SetAction(parseResult =>
{
    var file = parseResult.GetValue(runlenFileArg)!;
    Console.WriteLine(RunLengthAnalyzer.Analyze(file));
});
rootCmd.Subcommands.Add(runlenCmd);

// --- repeats ---
var repeatsCmd = new Command("repeats", "Repeat sequence detection (tandem repeats, microsatellites)");
var repeatsFileArg = new Argument<string>("file") { Description = "FASTA/FASTQ file path" };
var repeatsMinLenOpt = new Option<int>("--min-length", "-l") { DefaultValueFactory = _ => 10, Description = "Minimum repeat length" };
var repeatsTopNOpt = new Option<int>("--top", "-n") { DefaultValueFactory = _ => 20, Description = "Number of top results" };
repeatsCmd.Arguments.Add(repeatsFileArg);
repeatsCmd.Options.Add(repeatsMinLenOpt);
repeatsCmd.Options.Add(repeatsTopNOpt);
repeatsCmd.SetAction(parseResult =>
{
    var file = parseResult.GetValue(repeatsFileArg)!;
    var minLen = parseResult.GetValue(repeatsMinLenOpt);
    var topN = parseResult.GetValue(repeatsTopNOpt);
    Console.WriteLine(RepeatsAnalyzer.Analyze(file, minLen, topN));
});
rootCmd.Subcommands.Add(repeatsCmd);

// --- compare ---
var compareCmd = new Command("compare", "Compare two sequences (edit distance, SNP/indel detection)");
var compareFileAArg = new Argument<string>("file-a") { Description = "First FASTA/FASTQ file" };
var compareFileBArg = new Argument<string>("file-b") { Description = "Second FASTA/FASTQ file" };
var compareCtxOpt = new Option<int>("--context", "-c") { DefaultValueFactory = _ => 5, Description = "Context size around differences" };
compareCmd.Arguments.Add(compareFileAArg);
compareCmd.Arguments.Add(compareFileBArg);
compareCmd.Options.Add(compareCtxOpt);
compareCmd.SetAction(parseResult =>
{
    var fileA = parseResult.GetValue(compareFileAArg)!;
    var fileB = parseResult.GetValue(compareFileBArg)!;
    var ctx = parseResult.GetValue(compareCtxOpt);
    Console.WriteLine(CompareAnalyzer.Analyze(fileA, fileB, ctx));
});
rootCmd.Subcommands.Add(compareCmd);

// --- pmi ---
var pmiCmd = new Command("pmi", "Pointwise mutual information (base/residue association)");
var pmiFileArg = new Argument<string>("file") { Description = "FASTA/FASTQ file path" };
var pmiWinOpt = new Option<int>("--window", "-w") { DefaultValueFactory = _ => 10, Description = "Window size" };
var pmiModeOpt = new Option<string>("--mode", "-m") { DefaultValueFactory = _ => "single", Description = "Mode: single, multi" };
var pmiTopOpt = new Option<int>("--top", "-n") { DefaultValueFactory = _ => 20, Description = "Number of top pairs" };
pmiCmd.Arguments.Add(pmiFileArg);
pmiCmd.Options.Add(pmiWinOpt);
pmiCmd.Options.Add(pmiModeOpt);
pmiCmd.Options.Add(pmiTopOpt);
pmiCmd.SetAction(parseResult =>
{
    var file = parseResult.GetValue(pmiFileArg)!;
    var win = parseResult.GetValue(pmiWinOpt);
    var mode = parseResult.GetValue(pmiModeOpt)!;
    var topN = parseResult.GetValue(pmiTopOpt);
    Console.WriteLine(PmiAnalyzer.Analyze(file, win, mode, topN));
});
rootCmd.Subcommands.Add(pmiCmd);

// --- ncd ---
var ncdCmd = new Command("ncd", "Pairwise NCD distance matrix between sequences");
var ncdFilesArg = new Argument<string[]>("files") { Description = "Two or more FASTA/FASTQ files", Arity = new ArgumentArity(2, 99) };
ncdCmd.Arguments.Add(ncdFilesArg);
ncdCmd.SetAction(parseResult =>
{
    var files = parseResult.GetValue(ncdFilesArg)!;
    Console.WriteLine(NcdAnalyzer.Analyze(files));
});
rootCmd.Subcommands.Add(ncdCmd);

// --- phylogeny ---
var phyloCmd = new Command("phylogeny", "Build phylogenetic tree (UPGMA on NCD) from multiple sequences");
var phyloFilesArg = new Argument<string[]>("files") { Description = "Three or more FASTA/FASTQ files", Arity = new ArgumentArity(3, 99) };
phyloCmd.Arguments.Add(phyloFilesArg);
phyloCmd.SetAction(parseResult =>
{
    var files = parseResult.GetValue(phyloFilesArg)!;
    Console.WriteLine(PhylogenyAnalyzer.Analyze(files));
});
rootCmd.Subcommands.Add(phyloCmd);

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
