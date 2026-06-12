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

// --- position-grammar ---
var pgCmd = new Command("position-grammar", "Discover position-specific k-mers across multiple sequences");
var pgFileArg = new Argument<string>("file") { Description = "Multi-sequence FASTA file" };
var pgKmerOpt = new Option<int>("--kmer", "-k") { DefaultValueFactory = _ => 6, Description = "K-mer size" };
var pgBinsOpt = new Option<int>("--bins", "-b") { DefaultValueFactory = _ => 10, Description = "Position bins" };
var pgTopOpt = new Option<int>("--top", "-n") { DefaultValueFactory = _ => 20, Description = "Number of top k-mers" };
pgCmd.Arguments.Add(pgFileArg);
pgCmd.Options.Add(pgKmerOpt);
pgCmd.Options.Add(pgBinsOpt);
pgCmd.Options.Add(pgTopOpt);
pgCmd.SetAction(parseResult =>
{
    var file = parseResult.GetValue(pgFileArg)!;
    var kmer = parseResult.GetValue(pgKmerOpt);
    var bins = parseResult.GetValue(pgBinsOpt);
    var top = parseResult.GetValue(pgTopOpt);
    Console.WriteLine(PositionGrammarAnalyzer.Analyze(file, kmer, bins, top));
});
rootCmd.Subcommands.Add(pgCmd);

// --- dot-plot ---
var dpCmd = new Command("dot-plot", "Dot plot comparison (2D similarity matrix)");
var dpFileAArg = new Argument<string>("file-a") { Description = "First FASTA/FASTQ file" };
var dpFileBOpt = new Option<string?>("--file-b", "-b") { Description = "Second file (omit for self-comparison)" };
var dpWinOpt = new Option<int>("--window", "-w") { DefaultValueFactory = _ => 100, Description = "Window size" };
var dpStepOpt = new Option<int>("--step", "-s") { DefaultValueFactory = _ => 50, Description = "Step size" };
var dpFmtOpt = new Option<string>("--format", "-f") { DefaultValueFactory = _ => "ascii", Description = "Output: ascii, data" };
var dpWidthOpt = new Option<int>("--width") { DefaultValueFactory = _ => 60, Description = "Display width (columns)" };
dpCmd.Arguments.Add(dpFileAArg);
dpCmd.Options.Add(dpFileBOpt);
dpCmd.Options.Add(dpWinOpt);
dpCmd.Options.Add(dpStepOpt);
dpCmd.Options.Add(dpFmtOpt);
dpCmd.Options.Add(dpWidthOpt);
dpCmd.SetAction(parseResult =>
{
    var fileA = parseResult.GetValue(dpFileAArg)!;
    var fileB = parseResult.GetValue(dpFileBOpt);
    var win = parseResult.GetValue(dpWinOpt);
    var step = parseResult.GetValue(dpStepOpt);
    var fmt = parseResult.GetValue(dpFmtOpt)!;
    var w = parseResult.GetValue(dpWidthOpt);
    Console.WriteLine(DotPlotAnalyzer.Analyze(fileA, fileB, win, step, fmt, w));
});
rootCmd.Subcommands.Add(dpCmd);

// --- bpe ---
var bpeCmd = new Command("bpe", "BPE tokenization for motif discovery");
var bpeFileArg = new Argument<string>("file") { Description = "FASTA/FASTQ file path" };
var bpeVocabOpt = new Option<int>("--vocab-size", "-v") { DefaultValueFactory = _ => 64, Description = "Target vocabulary size" };
var bpeTopOpt = new Option<int>("--top", "-n") { DefaultValueFactory = _ => 20, Description = "Number of top tokens" };
bpeCmd.Arguments.Add(bpeFileArg);
bpeCmd.Options.Add(bpeVocabOpt);
bpeCmd.Options.Add(bpeTopOpt);
bpeCmd.SetAction(parseResult =>
{
    var file = parseResult.GetValue(bpeFileArg)!;
    var vocab = parseResult.GetValue(bpeVocabOpt);
    var topN = parseResult.GetValue(bpeTopOpt);
    Console.WriteLine(BpeAnalyzer.Analyze(file, vocab, topN));
});
rootCmd.Subcommands.Add(bpeCmd);

// --- lz ---
var lzCmd = new Command("lz", "LZ dictionary analysis for repeat vocabulary");
var lzFileArg = new Argument<string>("file") { Description = "FASTA/FASTQ file path" };
var lzModeOpt = new Option<string>("--mode", "-m") { DefaultValueFactory = _ => "lz78", Description = "Mode: lz78, lz77" };
var lzTopOpt = new Option<int>("--top", "-n") { DefaultValueFactory = _ => 20, Description = "Number of top results" };
lzCmd.Arguments.Add(lzFileArg);
lzCmd.Options.Add(lzModeOpt);
lzCmd.Options.Add(lzTopOpt);
lzCmd.SetAction(parseResult =>
{
    var file = parseResult.GetValue(lzFileArg)!;
    var mode = parseResult.GetValue(lzModeOpt)!;
    var topN = parseResult.GetValue(lzTopOpt);
    Console.WriteLine(LzAnalyzer.Analyze(file, mode, topN));
});
rootCmd.Subcommands.Add(lzCmd);

// --- wavelet ---
var waveletCmd = new Command("wavelet", "Wavelet multi-resolution analysis");
var waveletFileArg = new Argument<string>("file") { Description = "FASTA/FASTQ file path" };
var waveletLevelsOpt = new Option<int>("--levels", "-l") { DefaultValueFactory = _ => 4, Description = "Decomposition levels" };
var waveletKindOpt = new Option<string>("--wavelet", "-w") { DefaultValueFactory = _ => "haar", Description = "Wavelet: haar, db4" };
var waveletEncOpt = new Option<string>("--encoding", "-e") { DefaultValueFactory = _ => "gc", Description = "Encoding: raw, gc, hydrophobicity" };
waveletCmd.Arguments.Add(waveletFileArg);
waveletCmd.Options.Add(waveletLevelsOpt);
waveletCmd.Options.Add(waveletKindOpt);
waveletCmd.Options.Add(waveletEncOpt);
waveletCmd.SetAction(parseResult =>
{
    var file = parseResult.GetValue(waveletFileArg)!;
    var levels = parseResult.GetValue(waveletLevelsOpt);
    var kind = parseResult.GetValue(waveletKindOpt)!;
    var enc = parseResult.GetValue(waveletEncOpt)!;
    Console.WriteLine(WaveletAnalyzer.Analyze(file, levels, kind, enc));
});
rootCmd.Subcommands.Add(waveletCmd);

// --- perm-entropy ---
var permCmd = new Command("perm-entropy", "Permutation entropy (genome complexity)");
var permFileArg = new Argument<string>("file") { Description = "FASTA/FASTQ file path" };
var permOrderOpt = new Option<int>("--max-order", "-o") { DefaultValueFactory = _ => 7, Description = "Maximum order" };
permCmd.Arguments.Add(permFileArg);
permCmd.Options.Add(permOrderOpt);
permCmd.SetAction(parseResult =>
{
    var file = parseResult.GetValue(permFileArg)!;
    var order = parseResult.GetValue(permOrderOpt);
    Console.WriteLine(PermEntropyAnalyzer.Analyze(file, order));
});
rootCmd.Subcommands.Add(permCmd);

// --- spectral-entropy ---
var specCmd = new Command("spectral-entropy", "Spectral entropy and 1/f noise analysis");
var specFileArg = new Argument<string>("file") { Description = "FASTA/FASTQ file path" };
var specEncOpt = new Option<string>("--encoding", "-e") { DefaultValueFactory = _ => "gc", Description = "Encoding: raw, gc, hydrophobicity" };
specCmd.Arguments.Add(specFileArg);
specCmd.Options.Add(specEncOpt);
specCmd.SetAction(parseResult =>
{
    var file = parseResult.GetValue(specFileArg)!;
    var enc = parseResult.GetValue(specEncOpt)!;
    Console.WriteLine(SpectralEntropyAnalyzer.Analyze(file, enc));
});
rootCmd.Subcommands.Add(specCmd);

// --- complement ---
var compCmd = new Command("complement", "Generate complement or reverse complement strand");
var compFileArg = new Argument<string>("file") { Description = "FASTA/FASTQ file path" };
var compRevOpt = new Option<bool>("--reverse", "-r") { DefaultValueFactory = _ => true, Description = "Reverse complement (default true)" };
compCmd.Arguments.Add(compFileArg);
compCmd.Options.Add(compRevOpt);
compCmd.SetAction(parseResult =>
{
    var file = parseResult.GetValue(compFileArg)!;
    var rev = parseResult.GetValue(compRevOpt);
    Console.WriteLine(ComplementAnalyzer.Analyze(file, rev));
});
rootCmd.Subcommands.Add(compCmd);

// --- translate ---
var transCmd = new Command("translate", "Translate DNA/RNA to protein");
var transFileArg = new Argument<string>("file") { Description = "FASTA/FASTQ file path" };
var transFrameOpt = new Option<int>("--frame", "-f") { DefaultValueFactory = _ => 0, Description = "Reading frame (0, 1, or 2)" };
var transAllOpt = new Option<bool>("--all-frames", "-a") { DefaultValueFactory = _ => false, Description = "Translate all 6 frames" };
transCmd.Arguments.Add(transFileArg);
transCmd.Options.Add(transFrameOpt);
transCmd.Options.Add(transAllOpt);
transCmd.SetAction(parseResult =>
{
    var file = parseResult.GetValue(transFileArg)!;
    var frame = parseResult.GetValue(transFrameOpt);
    var all = parseResult.GetValue(transAllOpt);
    Console.WriteLine(TranslateAnalyzer.Analyze(file, frame, all));
});
rootCmd.Subcommands.Add(transCmd);

// --- orf ---
var orfCmd = new Command("orf", "Find open reading frames (6-frame scan)");
var orfFileArg = new Argument<string>("file") { Description = "FASTA/FASTQ file path" };
var orfMinOpt = new Option<int>("--min-length", "-l") { DefaultValueFactory = _ => 100, Description = "Minimum ORF length in bp" };
orfCmd.Arguments.Add(orfFileArg);
orfCmd.Options.Add(orfMinOpt);
orfCmd.SetAction(parseResult =>
{
    var file = parseResult.GetValue(orfFileArg)!;
    var minLen = parseResult.GetValue(orfMinOpt);
    Console.WriteLine(OrfAnalyzer.Analyze(file, minLen));
});
rootCmd.Subcommands.Add(orfCmd);

// --- codon-usage ---
var codonCmd = new Command("codon-usage", "Codon usage frequency and RSCU bias");
var codonFileArg = new Argument<string>("file") { Description = "FASTA/FASTQ file path" };
var codonFrameOpt = new Option<int>("--frame", "-f") { DefaultValueFactory = _ => 0, Description = "Reading frame (0, 1, or 2)" };
codonCmd.Arguments.Add(codonFileArg);
codonCmd.Options.Add(codonFrameOpt);
codonCmd.SetAction(parseResult =>
{
    var file = parseResult.GetValue(codonFileArg)!;
    var frame = parseResult.GetValue(codonFrameOpt);
    Console.WriteLine(CodonUsageAnalyzer.Analyze(file, frame));
});
rootCmd.Subcommands.Add(codonCmd);

// --- gc-profile ---
var gcCmd = new Command("gc-profile", "GC content sliding window profile");
var gcFileArg = new Argument<string>("file") { Description = "FASTA/FASTQ file path" };
var gcWinOpt = new Option<int>("--window", "-w") { DefaultValueFactory = _ => 100, Description = "Window size" };
var gcStepOpt = new Option<int>("--step", "-s") { DefaultValueFactory = _ => 0, Description = "Step size (0 = half window)" };
gcCmd.Arguments.Add(gcFileArg);
gcCmd.Options.Add(gcWinOpt);
gcCmd.Options.Add(gcStepOpt);
gcCmd.SetAction(parseResult =>
{
    var file = parseResult.GetValue(gcFileArg)!;
    var win = parseResult.GetValue(gcWinOpt);
    var step = parseResult.GetValue(gcStepOpt);
    Console.WriteLine(GcProfileAnalyzer.Analyze(file, win, step));
});
rootCmd.Subcommands.Add(gcCmd);

// --- search ---
var searchSeqCmd = new Command("search", "Search for IUPAC pattern in sequence");
var searchSeqFileArg = new Argument<string>("file") { Description = "FASTA/FASTQ file path" };
var searchSeqPatternArg = new Argument<string>("pattern") { Description = "IUPAC pattern (e.g. ATG, ATR, NATG)" };
var searchSeqRcOpt = new Option<bool>("--include-reverse", "-r") { DefaultValueFactory = _ => false, Description = "Also search reverse complement" };
searchSeqCmd.Arguments.Add(searchSeqFileArg);
searchSeqCmd.Arguments.Add(searchSeqPatternArg);
searchSeqCmd.Options.Add(searchSeqRcOpt);
searchSeqCmd.SetAction(parseResult =>
{
    var file = parseResult.GetValue(searchSeqFileArg)!;
    var pattern = parseResult.GetValue(searchSeqPatternArg)!;
    var rc = parseResult.GetValue(searchSeqRcOpt);
    Console.WriteLine(SearchAnalyzer.Analyze(file, pattern, rc));
});
rootCmd.Subcommands.Add(searchSeqCmd);

// --- fingerprint ---
var fpCmd = new Command("fingerprint", "Sequence hash fingerprint (dedup, quick screening)");
var fpFileArg = new Argument<string>("file") { Description = "FASTA/FASTQ file path" };
fpCmd.Arguments.Add(fpFileArg);
fpCmd.SetAction(parseResult =>
{
    var file = parseResult.GetValue(fpFileArg)!;
    Console.WriteLine(FingerprintAnalyzer.Analyze(file));
});
rootCmd.Subcommands.Add(fpCmd);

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
