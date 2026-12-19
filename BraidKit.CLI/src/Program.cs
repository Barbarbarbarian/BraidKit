using System.CommandLine;
using System.Text;
using BraidKit.Core.Analysis;
using BraidKit.Core.Core;
using BraidKit.Core.DataSource;
using BraidKit.Core.IO;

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

    SeqSearchResult result;
    try
    {
        result = await service.SearchAsync(new SeqSearchRequest
        {
            Query = query,
            Database = db,
            MaxResults = max,
            Organism = org,
        });
    }
    catch (HttpRequestException ex)
    {
        Console.Error.WriteLine(ErrorResult.FromNetworkException(ex));
        return;
    }
    catch (TaskCanceledException ex)
    {
        Console.Error.WriteLine(ErrorResult.FromNetworkException(ex));
        return;
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine(ErrorResult.FromException(ex));
        return;
    }

    if (result.Records.Count == 0)
    {
        Console.Error.WriteLine("No results found.");
        return;
    }

    // Soft validation warnings (e.g. species mismatch) go to stderr — matches the established
    // convention where advisory text uses stderr (see blast-status NCBI polling notice) and stdout
    // stays parse-clean for piping the result rows.
    foreach (var w in result.Warnings)
        Console.Error.WriteLine(w);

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
var fetchCmd = new Command("fetch-seq", "Download sequence by accession (supports sub-region for large chromosomes)");
var fetchDbArg = new Argument<string>("database") { Description = "Database: ncbi, ensembl, uniprot" };
var fetchIdArg = new Argument<string>("id") { Description = "Accession ID (e.g. NM_001256799, P04637)" };
var fetchDirArg = new Argument<string>("output-dir") { Description = "Directory to save FASTA file" };
var fetchTimeoutOpt = new Option<int>("--timeout") { DefaultValueFactory = _ => 300, Description = "HTTP timeout in seconds (large chromosomes need more than the 100s default)" };
var fetchRegionOpt = new Option<string?>("--region") { Description = "Sub-region to fetch, 1-based inclusive (e.g. 1-2000000). Strongly recommended for whole chromosomes" };
var fetchFormatOpt = new Option<string>("--format") { DefaultValueFactory = _ => "fasta", Description = "Output format: fasta (default) or genbank (annotated flatfile with FEATURES — database must be ncbi)" };
fetchCmd.Arguments.Add(fetchDbArg);
fetchCmd.Arguments.Add(fetchIdArg);
fetchCmd.Arguments.Add(fetchDirArg);
fetchCmd.Options.Add(fetchTimeoutOpt);
fetchCmd.Options.Add(fetchRegionOpt);
fetchCmd.Options.Add(fetchFormatOpt);
fetchCmd.SetAction(async (parseResult, token) =>
{
    var db = parseResult.GetValue(fetchDbArg)!;
    var id = parseResult.GetValue(fetchIdArg)!;
    var dir = parseResult.GetValue(fetchDirArg)!;
    var timeout = parseResult.GetValue(fetchTimeoutOpt);
    var regionStr = parseResult.GetValue(fetchRegionOpt);
    var format = parseResult.GetValue(fetchFormatOpt)!.ToLowerInvariant();

    // Parse --region as start-stop (1-based inclusive). Reject garbage early with a
    // targeted message instead of a cryptic downstream failure.
    long? regionStart = null, regionStop = null;
    if (!string.IsNullOrEmpty(regionStr))
    {
        var m = System.Text.RegularExpressions.Regex.Match(regionStr, @"^(\d+)-(\d+)$");
        if (!m.Success)
        {
            Console.Error.WriteLine($"Error: invalid --region \"{regionStr}\". Expected <start>-<stop>, e.g. --region 1-2000000 (1-based, inclusive).");
            return;
        }
        regionStart = long.Parse(m.Groups[1].Value);
        regionStop = long.Parse(m.Groups[2].Value);
        if (regionStop < regionStart)
        {
            Console.Error.WriteLine($"Error: --region stop ({regionStop}) must be >= start ({regionStart}).");
            return;
        }
    }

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

    if (format is not ("fasta" or "genbank"))
    {
        Console.Error.WriteLine($"Error: unsupported --format \"{format}\". Supported: fasta, genbank.");
        return;
    }
    if (format == "genbank" && !db.Equals("ncbi", StringComparison.OrdinalIgnoreCase))
    {
        Console.Error.WriteLine("Error: --format genbank requires database=ncbi (Ensembl/UniProt have no GenBank flatfile).");
        return;
    }

    if (format == "genbank")
    {
        // Annotated flatfile: FEATURES with /product, /translation... — raw text, not a SeqRecord,
        // so it skips the FASTA record pipeline entirely (BK-8). Region maps to efetch's native
        // seq_start/seq_stop like the FASTA path.
        string gbText;
        try
        {
            var ncbi = ServiceFactory.CreateNcbiService(new HttpClientHandler(),
                TimeSpan.FromSeconds(Math.Max(1, timeout)));
            gbText = await ncbi.FetchGenBankTextAsync(id,
                new FetchOptions { Start = regionStart, Stop = regionStop });
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ErrorResult.FromNetworkException(ex));
            return;
        }

        if (string.IsNullOrWhiteSpace(gbText))
        {
            Console.Error.WriteLine($"Record not found: {id}");
            return;
        }
        // Every GenBank flatfile starts with LOCUS. NCBI reports unknown ids as an HTTP 200
        // error page ("Failed to understand id") — same class of trap the FASTA path's
        // header-line check guards against; never save that as a .gb file.
        if (!gbText.TrimStart().StartsWith("LOCUS", StringComparison.Ordinal))
        {
            Console.Error.WriteLine($"NCBI did not return a GenBank flatfile for {id} (unknown id or server error).");
            return;
        }

        var gbPath = Path.Combine(dir, $"{SanitizeFilename(id)}.gb");
        await File.WriteAllTextAsync(gbPath, gbText);
        Console.WriteLine($"Saved: {gbPath} ({gbText.Length:N0} chars)");
        return;
    }

    SeqRecord? record;
    try
    {
        // Handler overload + explicit timeout. The HttpClient overload would silently DROP the
        // timeout for NCBI (it builds a fresh default client for the retry handler) — exactly
        // the bug that made --timeout look real while every fetch still died at 100 s.
        var svc = ServiceFactory.Create(db, new HttpClientHandler(),
            TimeSpan.FromSeconds(Math.Max(1, timeout)));
        record = await svc!.FetchSequenceAsync(id,
            new FetchOptions { Start = regionStart, Stop = regionStop });
    }
    catch (NotSupportedException ex)
    {
        Console.Error.WriteLine($"Error: {ex.Message}");
        return;
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine(ErrorResult.FromNetworkException(ex));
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
    FastaWriter.Write(writer, record.Accession, record.Name, record.Organism, record.Sequence);

    // Soft validation warnings (e.g. accession prefix vs description mismatch) go to stderr so
    // stdout stays parse-clean. A user piping the "Saved:" line gets a clean signal while still
    // being warned about a possible wrong-version fetch.
    foreach (var w in record.Warnings)
        Console.Error.WriteLine(w);

    Console.WriteLine($"Saved: {path} ({record.Sequence.Length:N0} bp/aa)");
});
rootCmd.Subcommands.Add(fetchCmd);

// --- annot ---
// Curated feature-table lookup (domains, motifs, chains, active sites, disulfides...).
// This is annotation lookup, not de-novo domain prediction — the Swiss-Prot/Pfam facts
// come from UniProt; offline de-novo domain discovery would need profile HMMs.
var anCmd = new Command("annot", "Fetch UniProt curated annotations (domains, motifs, chains, sites)");
var anDbArg = new Argument<string>("database") { Description = "Database: uniprot, ncbi (ncbi = resolve GenBank nucleotide to its UniProt protein first)" };
var anIdArg = new Argument<string>("id") { Description = "Accession (e.g. P00766, or a GenBank nucleotide id like LC948067.1 with database=ncbi)" };
anCmd.Arguments.Add(anDbArg);
anCmd.Arguments.Add(anIdArg);
anCmd.SetAction(async (parseResult, token) =>
{
    var db = parseResult.GetValue(anDbArg)!;
    var id = parseResult.GetValue(anIdArg)!;

    if (db != "uniprot" && db != "ncbi")
    {
        Console.Error.WriteLine($"Unsupported database: {db}. annot supports: uniprot, ncbi");
        return;
    }

    try
    {
        using var http = new HttpClient(new HttpClientHandler());
        var uniprot = new UniProtService(http);

        if (db == "ncbi")
        {
            // Bridge the workflow gap: user has a GenBank nucleotide record and wants curated
            // UniProt annotations for its product. Resolve via GeneID xref (precise), falling
            // back to gene-symbol search. Never silently guess: 0 hits → error, many → list.
            var ncbi = new NcbiService(http);
            var resolved = await AnnotResolver.ResolveAsync(ncbi, uniprot, id);

            foreach (var note in resolved.Notes)
                Console.Error.WriteLine($"(annot) {note}");

            if (resolved.Candidates.Count == 0)
            {
                Console.Error.WriteLine($"Error: no UniProt protein found for nucleotide record {id}. " +
                                        "The record may be non-coding, or its gene may lack a UniProt entry. " +
                                        "Try 'annot uniprot <accession>' directly if you know the protein.");
                return;
            }

            if (resolved.Candidates.Count > 1)
            {
                Console.Error.WriteLine($"Multiple UniProt proteins map to {id} — pick one:");
                for (int i = 0; i < resolved.Candidates.Count; i++)
                {
                    var c = resolved.Candidates[i];
                    var tag = c.Organism ?? c.Gene;
                    Console.Error.WriteLine($"  {i + 1}. {c.Accession}  {c.Name ?? "?"}{(tag is not null ? $"  [{tag}]" : "")}");
                }
                Console.Error.WriteLine($"Then run: braidkit annot uniprot <accession>");

                // Guard against the gene-name-fallback trap: gene symbols are reused across
                // unrelated viruses/genomes ("VP2" exists in parvo-, circo- and cressdnavicotic
                // viruses). If NO candidate's organism shares a distinctive word with the GenBank
                // record's organism, the matches are probably namesakes, not homologues.
                var genericWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                    { "virus", "isolate", "strain", "human", "complex", "protein" };
                if (resolved.SourceOrganism is { } src)
                {
                    var distinctive = src.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                        .Where(w => w.Length > 3 && !genericWords.Contains(w))
                        .ToList();
                    if (distinctive.Count > 0 && resolved.Candidates.All(c => c.Organism is null
                            || !distinctive.Any(w => c.Organism.Contains(w, StringComparison.OrdinalIgnoreCase))))
                    {
                        Console.Error.WriteLine($"Warning: none of these candidates is from \"{src}\". " +
                            "Gene names are reused across unrelated organisms — the target protein may be " +
                            "named differently in UniProt (e.g. parvovirus VP2 is annotated inside the VP1 entry). " +
                            $"Try: braidkit search-seq uniprot \"{src}\"");
                    }
                }
                return;
            }

            var winner = resolved.Candidates[0];
            Console.WriteLine($"# Source: GenBank nucleotide {id} → UniProt {winner.Accession}");
            var annot = await uniprot.FetchAnnotationsAsync(winner.Accession);
            Console.WriteLine(AnnotAnalyzer.Analyze(annot.Record, annot.Features));
            return;
        }

        var directAnnot = await uniprot.FetchAnnotationsAsync(id);
        Console.WriteLine(AnnotAnalyzer.Analyze(directAnnot.Record, directAnnot.Features));
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine(ErrorResult.FromNetworkException(ex));
    }
});
rootCmd.Subcommands.Add(anCmd);

// --- databases ---
var dbCmd = new Command("databases", "List supported sequence databases");
dbCmd.SetAction(_ =>
{
    Console.WriteLine("Supported databases:");
    Console.WriteLine("  ncbi     NCBI GenBank — nucleotide and protein sequences");
    Console.WriteLine("  ensembl  Ensembl — genome sequences, transcripts, gene annotations");
    Console.WriteLine("  uniprot  UniProt — protein sequences, functional annotations");
    Console.WriteLine("  cbioportal  cBioPortal — cancer genomics, mutation data (TCGA)");
});
rootCmd.Subcommands.Add(dbCmd);

// --- shared region options ---
var regionStartOpt = new Option<int>("--start") { DefaultValueFactory = _ => 0, Description = "Region start (1-based, 0=full)" };
var regionEndOpt = new Option<int>("--end") { DefaultValueFactory = _ => 0, Description = "Region end (1-based, 0=full)" };
var cdsOpt = new Option<bool>("--cds") { DefaultValueFactory = _ => EnvBool("BRAIDKIT_CDS"), Description = "Auto-detect CDS (longest ORF, trim UTRs) [env: BRAIDKIT_CDS=1]" };

static bool EnvBool(string key) => Environment.GetEnvironmentVariable(key) is "1" or "true";
static int EnvInt(string key, int fallback) => int.TryParse(Environment.GetEnvironmentVariable(key), out var v) ? v : fallback;

// --- k-mer ---
var kmerCmd = new Command("kmer", "k-mer frequency, entropy, and Zipf analysis");
var kmerFileArg = new Argument<string>("file") { Description = "FASTA/FASTQ file path" };
var kmerMaxNOpt = new Option<int>("--max-n", "-n") { DefaultValueFactory = _ => 6, Description = "Maximum n-gram size" };
var kmerTransOpt = new Option<bool>("--translate", "-t") { DefaultValueFactory = _ => false, Description = "Translate DNA/RNA to protein first (frame 0)" };
var kmerAggregateOpt = new Option<bool>("--aggregate") { DefaultValueFactory = _ => false, Description = "Pool all records into one k-mer distribution (junction k-mers at record boundaries included)" };
var kmerShuffleOpt = new Option<bool>("--shuffle-control") { DefaultValueFactory = _ => false, Description = "Composition-matched shuffle null; S_k = Cond.H_shuf − Cond.H_real = per-base context structure beyond composition (implies aggregation for multi-record files)" };
kmerCmd.Arguments.Add(kmerFileArg);
kmerCmd.Options.Add(kmerMaxNOpt);
kmerCmd.Options.Add(kmerTransOpt);
kmerCmd.Options.Add(kmerAggregateOpt);
kmerCmd.Options.Add(kmerShuffleOpt);
kmerCmd.Options.Add(regionStartOpt);
kmerCmd.Options.Add(regionEndOpt);
kmerCmd.Options.Add(cdsOpt);
kmerCmd.SetAction(parseResult =>
{
    var file = parseResult.GetValue(kmerFileArg)!;
    var maxN = parseResult.GetValue(kmerMaxNOpt);
    var trans = parseResult.GetValue(kmerTransOpt);
    var agg = parseResult.GetValue(kmerAggregateOpt);
    var sc = parseResult.GetValue(kmerShuffleOpt);
    var start = parseResult.GetValue(regionStartOpt);
    var end = parseResult.GetValue(regionEndOpt);
    var cds = parseResult.GetValue(cdsOpt);
    Console.WriteLine(KmerAnalyzer.Analyze(file, maxN, start, end, cds: cds, translate: trans, aggregate: agg, shuffleControl: sc));
});
rootCmd.Subcommands.Add(kmerCmd);

// --- entropy ---
var entropyCmd = new Command("entropy", "Sliding window entropy profile");
var entropyFileArg = new Argument<string>("file") { Description = "FASTA/FASTQ file path" };
var entropyWinOpt = new Option<int>("--window", "-w") { DefaultValueFactory = _ => 0, Description = "Window size (0 = auto-scale)" };
var entropyStepOpt = new Option<int>("--step", "-s") { DefaultValueFactory = _ => 0, Description = "Step size (0 = auto)" };
var entropyEncOpt = new Option<string>("--encoding", "-e") { DefaultValueFactory = _ => "raw", Description = "Encoding: raw, gc" };
var entropyIncludeAmbiguousOpt = new Option<bool>("--include-ambiguous") { DefaultValueFactory = _ => false, Description = "Include ambiguous codes (N/IUPAC/gap) in overall entropy (default: excluded; sliding window always keeps them)" };
var entropySummaryOpt = new Option<bool>("--summary") { DefaultValueFactory = _ => false, Description = "One line per record + min/median/mean/max block; no sliding-window profile (for multi-record files)" };
entropyCmd.Arguments.Add(entropyFileArg);
entropyCmd.Options.Add(entropyWinOpt);
entropyCmd.Options.Add(entropyStepOpt);
entropyCmd.Options.Add(entropyEncOpt);
entropyCmd.Options.Add(entropyIncludeAmbiguousOpt);
entropyCmd.Options.Add(entropySummaryOpt);
entropyCmd.Options.Add(regionStartOpt);
entropyCmd.Options.Add(regionEndOpt);
entropyCmd.Options.Add(cdsOpt);
entropyCmd.SetAction(parseResult =>
{
    var file = parseResult.GetValue(entropyFileArg)!;
    var win = parseResult.GetValue(entropyWinOpt);
    var step = parseResult.GetValue(entropyStepOpt);
    var enc = parseResult.GetValue(entropyEncOpt)!;
    var incAmbig = parseResult.GetValue(entropyIncludeAmbiguousOpt);
    var sum = parseResult.GetValue(entropySummaryOpt);
    var start = parseResult.GetValue(regionStartOpt);
    var end = parseResult.GetValue(regionEndOpt);
    var cds = parseResult.GetValue(cdsOpt);
    Console.WriteLine(EntropyAnalyzer.Analyze(file, win, step, enc, start, end, cds: cds, includeAmbiguous: incAmbig, summary: sum));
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
autocorrCmd.Options.Add(regionStartOpt);
autocorrCmd.Options.Add(regionEndOpt);
autocorrCmd.Options.Add(cdsOpt);
autocorrCmd.SetAction(parseResult =>
{
    var file = parseResult.GetValue(autocorrFileArg)!;
    var lag = parseResult.GetValue(autocorrLagOpt);
    var enc = parseResult.GetValue(autocorrEncOpt)!;
    var start = parseResult.GetValue(regionStartOpt);
    var end = parseResult.GetValue(regionEndOpt);
    var cds = parseResult.GetValue(cdsOpt);
    Console.WriteLine(AutocorrAnalyzer.Analyze(file, lag, enc, start, end, cds: cds));
});
rootCmd.Subcommands.Add(autocorrCmd);

// --- run-length ---
var runlenCmd = new Command("run-length", "Run-length analysis (homopolymer detection)");
var runlenFileArg = new Argument<string>("file") { Description = "FASTA/FASTQ file path" };
runlenCmd.Arguments.Add(runlenFileArg);
runlenCmd.Options.Add(regionStartOpt);
runlenCmd.Options.Add(regionEndOpt);
runlenCmd.Options.Add(cdsOpt);
runlenCmd.SetAction(parseResult =>
{
    var file = parseResult.GetValue(runlenFileArg)!;
    var start = parseResult.GetValue(regionStartOpt);
    var end = parseResult.GetValue(regionEndOpt);
    var cds = parseResult.GetValue(cdsOpt);
    Console.WriteLine(RunLengthAnalyzer.Analyze(file, start, end, cds: cds));
});
rootCmd.Subcommands.Add(runlenCmd);

// --- repeats ---
var repeatsCmd = new Command("repeats", "Repeat sequence detection (tandem repeats, microsatellites; --join for cross-contig)");
var repeatsFileArg = new Argument<string>("file") { Description = "FASTA/FASTQ file path" };
var repeatsMinLenOpt = new Option<int>("--min-length", "-l") { DefaultValueFactory = _ => 10, Description = "Minimum repeat length" };
var repeatsTopNOpt = new Option<int>("--top", "-n") { DefaultValueFactory = _ => 20, Description = "Number of top results" };
var repeatsJoinOpt = new Option<bool>("--join") { Description = "Join all records with 150N spacers and detect repeats across contigs (draft assemblies); occurrences reported as contig:position" };
repeatsCmd.Arguments.Add(repeatsFileArg);
repeatsCmd.Options.Add(repeatsMinLenOpt);
repeatsCmd.Options.Add(repeatsTopNOpt);
repeatsCmd.Options.Add(repeatsJoinOpt);
repeatsCmd.Options.Add(regionStartOpt);
repeatsCmd.Options.Add(regionEndOpt);
repeatsCmd.Options.Add(cdsOpt);
repeatsCmd.SetAction(parseResult =>
{
    var file = parseResult.GetValue(repeatsFileArg)!;
    var minLen = parseResult.GetValue(repeatsMinLenOpt);
    var topN = parseResult.GetValue(repeatsTopNOpt);
    var join = parseResult.GetValue(repeatsJoinOpt);
    var start = parseResult.GetValue(regionStartOpt);
    var end = parseResult.GetValue(regionEndOpt);
    var cds = parseResult.GetValue(cdsOpt);
    Console.WriteLine(RepeatsAnalyzer.Analyze(file, minLen, topN, start, end, cds: cds, join: join));
});
rootCmd.Subcommands.Add(repeatsCmd);

// --- repeat-array ---
var raCmd = new Command("repeat-array", "Detect regularly spaced repeat arrays (CRISPR/ART/DGR-style: mismatched copies at near-constant spacing)");
var raFileArg = new Argument<string>("file") { Description = "FASTA/FASTQ/GenBank file path" };
var raMinCopiesOpt = new Option<int>("--min-copies", "-c") { DefaultValueFactory = _ => 3, Description = "Minimum copies per array" };
var raSeedLenOpt = new Option<int>("--seed-len") { DefaultValueFactory = _ => 10, Description = "Seed word length (4-16)" };
var raMismatchOpt = new Option<int>("--mismatch") { DefaultValueFactory = _ => 1, Description = "Max mismatches between copy and seed" };
var raSpacingMinOpt = new Option<int>("--spacing-min") { DefaultValueFactory = _ => 60, Description = "Min start-to-start spacing" };
var raSpacingMaxOpt = new Option<int>("--spacing-max") { DefaultValueFactory = _ => 600, Description = "Max start-to-start spacing" };
var raShufflesOpt = new Option<int>("--shuffles") { DefaultValueFactory = _ => 100, Description = "Shuffle nulls for significance (0 = skip testing)" };
raCmd.Arguments.Add(raFileArg);
raCmd.Options.Add(raMinCopiesOpt);
raCmd.Options.Add(raSeedLenOpt);
raCmd.Options.Add(raMismatchOpt);
raCmd.Options.Add(raSpacingMinOpt);
raCmd.Options.Add(raSpacingMaxOpt);
raCmd.Options.Add(raShufflesOpt);
raCmd.Options.Add(regionStartOpt);
raCmd.Options.Add(regionEndOpt);
raCmd.SetAction(parseResult =>
{
    var file = parseResult.GetValue(raFileArg)!;
    var minCopies = parseResult.GetValue(raMinCopiesOpt);
    var seedLen = parseResult.GetValue(raSeedLenOpt);
    var mismatch = parseResult.GetValue(raMismatchOpt);
    var spacingMin = parseResult.GetValue(raSpacingMinOpt);
    var spacingMax = parseResult.GetValue(raSpacingMaxOpt);
    var shuffles = parseResult.GetValue(raShufflesOpt);
    var start = parseResult.GetValue(regionStartOpt);
    var end = parseResult.GetValue(regionEndOpt);
    Console.WriteLine(RepeatArrayAnalyzer.Analyze(file, minCopies, seedLen, mismatch, spacingMin, spacingMax, shuffles, start, end));
});
rootCmd.Subcommands.Add(raCmd);

// --- pmi ---
var pmiCmd = new Command("pmi", "Pointwise mutual information (base/residue association)");
var pmiFileArg = new Argument<string>("file") { Description = "FASTA/FASTQ file path" };
var pmiWinOpt = new Option<int>("--window", "-w") { DefaultValueFactory = _ => 10, Description = "Window size" };
var pmiModeOpt = new Option<string>("--mode", "-m") { DefaultValueFactory = _ => "single", Description = "Mode: single, multi, bpe" };
var pmiTopOpt = new Option<int>("--top", "-n") { DefaultValueFactory = _ => 20, Description = "Number of top pairs" };
var pmiBpeVocabOpt = new Option<int>("--bpe-vocab", "-v") { DefaultValueFactory = _ => 64, Description = "BPE vocab size (for --mode bpe)" };
pmiCmd.Arguments.Add(pmiFileArg);
pmiCmd.Options.Add(pmiWinOpt);
pmiCmd.Options.Add(pmiModeOpt);
pmiCmd.Options.Add(pmiTopOpt);
pmiCmd.Options.Add(pmiBpeVocabOpt);
pmiCmd.Options.Add(regionStartOpt);
pmiCmd.Options.Add(regionEndOpt);
pmiCmd.Options.Add(cdsOpt);
pmiCmd.SetAction(parseResult =>
{
    var file = parseResult.GetValue(pmiFileArg)!;
    var win = parseResult.GetValue(pmiWinOpt);
    var mode = parseResult.GetValue(pmiModeOpt)!;
    var topN = parseResult.GetValue(pmiTopOpt);
    var bpeVocab = parseResult.GetValue(pmiBpeVocabOpt);
    var start = parseResult.GetValue(regionStartOpt);
    var end = parseResult.GetValue(regionEndOpt);
    var cds = parseResult.GetValue(cdsOpt);
    Console.WriteLine(PmiAnalyzer.Analyze(file, win, mode, topN, start, end, cds: cds, bpeVocab: bpeVocab));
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
var phyloCmd = new Command("phylogeny", "Build phylogenetic tree (UPGMA) from multiple sequences");
var phyloFilesArg = new Argument<string[]>("files") { Description = "Three or more FASTA/FASTQ files", Arity = new ArgumentArity(3, 99) };
var phyloMethodOpt = new Option<string>("--method") { DefaultValueFactory = _ => "ncd", Description = "Distance: ncd (compression, near-duplicates) | kmer (k-mer composition, diverged sequences)" };
var phyloKOpt = new Option<int>("--k") { DefaultValueFactory = _ => 5, Description = "k-mer size for --method kmer (default 5)" };
var phyloMetricOpt = new Option<string>("--metric") { DefaultValueFactory = _ => "js", Description = "k-mer metric for --method kmer: js (Jensen-Shannon) | cos (cosine)" };
phyloCmd.Arguments.Add(phyloFilesArg);
phyloCmd.Options.Add(phyloMethodOpt);
phyloCmd.Options.Add(phyloKOpt);
phyloCmd.Options.Add(phyloMetricOpt);
phyloCmd.SetAction(parseResult =>
{
    var files = parseResult.GetValue(phyloFilesArg)!;
    var method = parseResult.GetValue(phyloMethodOpt) ?? "ncd";
    var k = parseResult.GetValue(phyloKOpt);
    var metric = parseResult.GetValue(phyloMetricOpt) ?? "js";
    Console.WriteLine(PhylogenyAnalyzer.Analyze(files, method, k, metric));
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
var dpFmtOpt = new Option<string>("--format", "-f") { DefaultValueFactory = _ => "ascii", Description = "Output: ascii, data, pairs (top similar window pairs — the list form for locating diverged repeats)" };
var dpWidthOpt = new Option<int>("--width") { DefaultValueFactory = _ => 60, Description = "Display width (columns)" };
var dpTopOpt = new Option<int>("--top", "-n") { DefaultValueFactory = _ => 10, Description = "Number of pairs for --format pairs" };
var dpMinSimOpt = new Option<double>("--min-sim") { DefaultValueFactory = _ => 0.5, Description = "Similarity floor for --format pairs (diverged repeats sit ~0.7-0.8; random DNA ~0.25-0.4)" };
var dpJoinOpt = new Option<bool>("--join") { Description = "Join multi-record files with 150N spacers so comparisons span contigs (positions reported as contig:position)" };
dpCmd.Arguments.Add(dpFileAArg);
dpCmd.Options.Add(dpFileBOpt);
dpCmd.Options.Add(dpWinOpt);
dpCmd.Options.Add(dpStepOpt);
dpCmd.Options.Add(dpFmtOpt);
dpCmd.Options.Add(dpWidthOpt);
dpCmd.Options.Add(dpTopOpt);
dpCmd.Options.Add(dpMinSimOpt);
dpCmd.Options.Add(dpJoinOpt);
dpCmd.SetAction(parseResult =>
{
    var fileA = parseResult.GetValue(dpFileAArg)!;
    var fileB = parseResult.GetValue(dpFileBOpt);
    var win = parseResult.GetValue(dpWinOpt);
    var step = parseResult.GetValue(dpStepOpt);
    var fmt = parseResult.GetValue(dpFmtOpt)!;
    var w = parseResult.GetValue(dpWidthOpt);
    var topN = parseResult.GetValue(dpTopOpt);
    var minSim = parseResult.GetValue(dpMinSimOpt);
    var join = parseResult.GetValue(dpJoinOpt);
    Console.WriteLine(DotPlotAnalyzer.Analyze(fileA, fileB, win, step, fmt, w, topN, minSim, join));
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
bpeCmd.Options.Add(regionStartOpt);
bpeCmd.Options.Add(regionEndOpt);
bpeCmd.Options.Add(cdsOpt);
bpeCmd.SetAction(parseResult =>
{
    var file = parseResult.GetValue(bpeFileArg)!;
    var vocab = parseResult.GetValue(bpeVocabOpt);
    var topN = parseResult.GetValue(bpeTopOpt);
    var start = parseResult.GetValue(regionStartOpt);
    var end = parseResult.GetValue(regionEndOpt);
    var cds = parseResult.GetValue(cdsOpt);
    Console.WriteLine(BpeAnalyzer.Analyze(file, vocab, topN, start, end, cds: cds));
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
lzCmd.Options.Add(regionStartOpt);
lzCmd.Options.Add(regionEndOpt);
lzCmd.Options.Add(cdsOpt);
lzCmd.SetAction(parseResult =>
{
    var file = parseResult.GetValue(lzFileArg)!;
    var mode = parseResult.GetValue(lzModeOpt)!;
    var topN = parseResult.GetValue(lzTopOpt);
    var start = parseResult.GetValue(regionStartOpt);
    var end = parseResult.GetValue(regionEndOpt);
    var cds = parseResult.GetValue(cdsOpt);
    Console.WriteLine(LzAnalyzer.Analyze(file, mode, topN, start, end, cds: cds));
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
waveletCmd.Options.Add(regionStartOpt);
waveletCmd.Options.Add(regionEndOpt);
waveletCmd.Options.Add(cdsOpt);
waveletCmd.SetAction(parseResult =>
{
    var file = parseResult.GetValue(waveletFileArg)!;
    var levels = parseResult.GetValue(waveletLevelsOpt);
    var kind = parseResult.GetValue(waveletKindOpt)!;
    var enc = parseResult.GetValue(waveletEncOpt)!;
    var start = parseResult.GetValue(regionStartOpt);
    var end = parseResult.GetValue(regionEndOpt);
    var cds = parseResult.GetValue(cdsOpt);
    Console.WriteLine(WaveletAnalyzer.Analyze(file, levels, kind, enc, start, end, cds: cds));
});
rootCmd.Subcommands.Add(waveletCmd);

// --- perm-entropy ---
var permCmd = new Command("perm-entropy", "Permutation entropy (genome complexity)");
var permFileArg = new Argument<string>("file") { Description = "FASTA/FASTQ file path" };
var permOrderOpt = new Option<int>("--max-order", "-o") { DefaultValueFactory = _ => 7, Description = "Maximum order" };
permCmd.Arguments.Add(permFileArg);
permCmd.Options.Add(permOrderOpt);
permCmd.Options.Add(regionStartOpt);
permCmd.Options.Add(regionEndOpt);
permCmd.Options.Add(cdsOpt);
permCmd.SetAction(parseResult =>
{
    var file = parseResult.GetValue(permFileArg)!;
    var order = parseResult.GetValue(permOrderOpt);
    var start = parseResult.GetValue(regionStartOpt);
    var end = parseResult.GetValue(regionEndOpt);
    var cds = parseResult.GetValue(cdsOpt);
    Console.WriteLine(PermEntropyAnalyzer.Analyze(file, order, start, end, cds: cds));
});
rootCmd.Subcommands.Add(permCmd);

// --- spectral-entropy ---
var specCmd = new Command("spectral-entropy", "Spectral entropy and 1/f noise analysis");
var specFileArg = new Argument<string>("file") { Description = "FASTA/FASTQ file path" };
var specEncOpt = new Option<string>("--encoding", "-e") { DefaultValueFactory = _ => "gc", Description = "Encoding: raw, gc, hydrophobicity" };
specCmd.Arguments.Add(specFileArg);
specCmd.Options.Add(specEncOpt);
specCmd.Options.Add(regionStartOpt);
specCmd.Options.Add(regionEndOpt);
specCmd.Options.Add(cdsOpt);
specCmd.SetAction(parseResult =>
{
    var file = parseResult.GetValue(specFileArg)!;
    var enc = parseResult.GetValue(specEncOpt)!;
    var start = parseResult.GetValue(regionStartOpt);
    var end = parseResult.GetValue(regionEndOpt);
    var cds = parseResult.GetValue(cdsOpt);
    Console.WriteLine(SpectralEntropyAnalyzer.Analyze(file, enc, start, end, cds: cds));
});
rootCmd.Subcommands.Add(specCmd);

// --- complement ---
var compCmd = new Command("complement", "Generate complement or reverse complement strand");
var compFileArg = new Argument<string>("file") { Description = "FASTA/FASTQ file path" };
var compRevOpt = new Option<bool>("--reverse", "-r") { DefaultValueFactory = _ => true, Description = "Reverse complement (default true)" };
compCmd.Arguments.Add(compFileArg);
compCmd.Options.Add(compRevOpt);
compCmd.Options.Add(regionStartOpt);
compCmd.Options.Add(regionEndOpt);
compCmd.Options.Add(cdsOpt);
compCmd.SetAction(parseResult =>
{
    var file = parseResult.GetValue(compFileArg)!;
    var rev = parseResult.GetValue(compRevOpt);
    var start = parseResult.GetValue(regionStartOpt);
    var end = parseResult.GetValue(regionEndOpt);
    var cds = parseResult.GetValue(cdsOpt);
    Console.WriteLine(ComplementAnalyzer.Analyze(file, rev, start, end, cds: cds));
});
rootCmd.Subcommands.Add(compCmd);

// --- translate ---
var transCmd = new Command("translate", "Translate DNA/RNA to protein");
var transFileArg = new Argument<string>("file") { Description = "FASTA/FASTQ file path" };
var transFrameOpt = new Option<int>("--frame", "-f") { DefaultValueFactory = _ => EnvInt("BRAIDKIT_FRAME", 1), Description = "Reading frame (1, 2, or 3) [env: BRAIDKIT_FRAME=1]" };
var transAllOpt = new Option<bool>("--all-frames", "-a") { DefaultValueFactory = _ => false, Description = "Translate all 6 frames" };
var tableOpt = new Option<int>("--table") { DefaultValueFactory = _ => 0, Description = "NCBI genetic-code table (1=standard, 2=vertebrate mito). 0 = auto (GenBank /transl_table= or standard)" };
var transCodeFileOpt = new Option<string?>("--code-file") { Description = "Custom variable-length code table (file of \"CODON AA\" lines; longest-match consumption — hypothesis testing, e.g. quadruplet codes). Conflicts with --table" };
transCmd.Arguments.Add(transFileArg);
transCmd.Options.Add(transFrameOpt);
transCmd.Options.Add(transAllOpt);
transCmd.Options.Add(tableOpt);
transCmd.Options.Add(transCodeFileOpt);
transCmd.Options.Add(regionStartOpt);
transCmd.Options.Add(regionEndOpt);
transCmd.Options.Add(cdsOpt);
transCmd.SetAction(parseResult =>
{
    var file = parseResult.GetValue(transFileArg)!;
    var frame = parseResult.GetValue(transFrameOpt) - 1;
    var all = parseResult.GetValue(transAllOpt);
    var start = parseResult.GetValue(regionStartOpt);
    var end = parseResult.GetValue(regionEndOpt);
    var cds = parseResult.GetValue(cdsOpt);
    var table = parseResult.GetValue(tableOpt);
    var codeFile = parseResult.GetValue(transCodeFileOpt);
    Console.WriteLine(TranslateAnalyzer.Analyze(file, frame, all, start, end, cds: cds, table: table, codeFile: codeFile));
});
rootCmd.Subcommands.Add(transCmd);

// --- orf ---
var orfCmd = new Command("orf", "Find open reading frames (6-frame scan)");
var orfFileArg = new Argument<string>("file") { Description = "FASTA/FASTQ file path" };
var orfMinOpt = new Option<int>("--min-length", "-l") { DefaultValueFactory = _ => 100, Description = "Minimum ORF length in bp" };
orfCmd.Arguments.Add(orfFileArg);
orfCmd.Options.Add(orfMinOpt);
orfCmd.Options.Add(tableOpt);
orfCmd.Options.Add(regionStartOpt);
orfCmd.Options.Add(regionEndOpt);
orfCmd.Options.Add(cdsOpt);
orfCmd.SetAction(parseResult =>
{
    var file = parseResult.GetValue(orfFileArg)!;
    var minLen = parseResult.GetValue(orfMinOpt);
    var start = parseResult.GetValue(regionStartOpt);
    var end = parseResult.GetValue(regionEndOpt);
    var cds = parseResult.GetValue(cdsOpt);
    var table = parseResult.GetValue(tableOpt);
    Console.WriteLine(OrfAnalyzer.Analyze(file, minLen, start, end, cds: cds, table: table));
});
rootCmd.Subcommands.Add(orfCmd);

// --- codon-usage ---
var codonCmd = new Command("codon-usage", "Codon usage frequency and RSCU bias");
var codonFileArg = new Argument<string>("file") { Description = "FASTA/FASTQ file path" };
var codonFrameOpt = new Option<int>("--frame", "-f") { DefaultValueFactory = _ => EnvInt("BRAIDKIT_FRAME", 1), Description = "Reading frame (1, 2, or 3) [env: BRAIDKIT_FRAME=1]" };
codonCmd.Arguments.Add(codonFileArg);
codonCmd.Options.Add(codonFrameOpt);
codonCmd.Options.Add(regionStartOpt);
codonCmd.Options.Add(regionEndOpt);
codonCmd.Options.Add(cdsOpt);
codonCmd.Options.Add(tableOpt);
codonCmd.SetAction(parseResult =>
{
    var file = parseResult.GetValue(codonFileArg)!;
    var frame = parseResult.GetValue(codonFrameOpt) - 1;
    var start = parseResult.GetValue(regionStartOpt);
    var end = parseResult.GetValue(regionEndOpt);
    var cds = parseResult.GetValue(cdsOpt);
    var table = parseResult.GetValue(tableOpt);
    Console.WriteLine(CodonUsageAnalyzer.Analyze(file, frame, start, end, cds: cds, table: table));
});
rootCmd.Subcommands.Add(codonCmd);

// --- gc-profile ---
var gcCmd = new Command("gc-profile", "GC content / GC skew sliding window profile");
var gcFileArg = new Argument<string>("file") { Description = "FASTA/FASTQ file path" };
var gcWinOpt = new Option<int>("--window", "-w") { DefaultValueFactory = _ => 0, Description = "Window size (0 = auto)" };
var gcStepOpt = new Option<int>("--step", "-s") { DefaultValueFactory = _ => 0, Description = "Step size (0 = auto)" };
var gcSkewOpt = new Option<bool>("--skew") { Description = "GC skew (G-C)/(G+C) instead of GC% — strand-bias / replication-origin signal" };
var gc4dOpt = new Option<bool>("--4d") { Description = "Skew restricted to four-fold degenerate 3rd positions of predicted genes (immune to protein-level selection; auto window >= 1kb)" };
gcCmd.Arguments.Add(gcFileArg);
gcCmd.Options.Add(gcWinOpt);
gcCmd.Options.Add(gcStepOpt);
gcCmd.Options.Add(gcSkewOpt);
gcCmd.Options.Add(gc4dOpt);
gcCmd.Options.Add(regionStartOpt);
gcCmd.Options.Add(regionEndOpt);
gcCmd.Options.Add(cdsOpt);
gcCmd.SetAction(parseResult =>
{
    var file = parseResult.GetValue(gcFileArg)!;
    var win = parseResult.GetValue(gcWinOpt);
    var step = parseResult.GetValue(gcStepOpt);
    var skew = parseResult.GetValue(gcSkewOpt);
    var fourD = parseResult.GetValue(gc4dOpt);
    var start = parseResult.GetValue(regionStartOpt);
    var end = parseResult.GetValue(regionEndOpt);
    var cds = parseResult.GetValue(cdsOpt);
    Console.WriteLine(GcProfileAnalyzer.Analyze(file, win, step, start, end, cds: cds, skew: skew, fourD: fourD));
});
rootCmd.Subcommands.Add(gcCmd);

// --- search ---
var searchSeqCmd = new Command("search", "Search for IUPAC pattern in sequence");
var searchSeqFileArg = new Argument<string>("file") { Description = "FASTA/FASTQ file path" };
var searchSeqPatternArg = new Argument<string>("pattern") { Description = "IUPAC pattern (e.g. ATG, ATR, NATG)" };
var searchSeqRcOpt = new Option<bool>("--include-reverse", "-r") { DefaultValueFactory = _ => false, Description = "Also search reverse complement" };
var searchSeqTranslateOpt = new Option<bool>("--translate", "-t") { DefaultValueFactory = _ => false, Description = "Search in translated protein (pattern = amino acid letters)" };
var searchSeqFrameOpt = new Option<int>("--frame", "-f") { DefaultValueFactory = _ => EnvInt("BRAIDKIT_FRAME", 1), Description = "Reading frame for --translate (1, 2, or 3) [env: BRAIDKIT_FRAME=1]" };
var searchSeqMismatchOpt = new Option<int>("--mismatch") { DefaultValueFactory = _ => 0, Description = "Allow up to K mismatches at constrained pattern positions (IUPAC wildcards never count; not combinable with --translate)" };
searchSeqCmd.Arguments.Add(searchSeqFileArg);
searchSeqCmd.Arguments.Add(searchSeqPatternArg);
searchSeqCmd.Options.Add(searchSeqRcOpt);
searchSeqCmd.Options.Add(searchSeqTranslateOpt);
searchSeqCmd.Options.Add(searchSeqFrameOpt);
searchSeqCmd.Options.Add(searchSeqMismatchOpt);
searchSeqCmd.Options.Add(regionStartOpt);
searchSeqCmd.Options.Add(regionEndOpt);
searchSeqCmd.Options.Add(cdsOpt);
searchSeqCmd.SetAction(parseResult =>
{
    var file = parseResult.GetValue(searchSeqFileArg)!;
    var pattern = parseResult.GetValue(searchSeqPatternArg)!;
    var rc = parseResult.GetValue(searchSeqRcOpt);
    var start = parseResult.GetValue(regionStartOpt);
    var end = parseResult.GetValue(regionEndOpt);
    var cds = parseResult.GetValue(cdsOpt);
    var translate = parseResult.GetValue(searchSeqTranslateOpt);
    var frame = parseResult.GetValue(searchSeqFrameOpt) - 1;
    var mismatch = parseResult.GetValue(searchSeqMismatchOpt);
    Console.WriteLine(SearchAnalyzer.Analyze(file, pattern, rc, start, end, cds: cds, translate: translate, frame: frame, mismatch: mismatch));
});
rootCmd.Subcommands.Add(searchSeqCmd);

// --- fingerprint ---
var fpCmd = new Command("fingerprint", "Sequence hash fingerprint (dedup, quick screening)");
var fpFileArg = new Argument<string>("file") { Description = "FASTA/FASTQ file path" };
fpCmd.Arguments.Add(fpFileArg);
fpCmd.Options.Add(regionStartOpt);
fpCmd.Options.Add(regionEndOpt);
fpCmd.Options.Add(cdsOpt);
fpCmd.SetAction(parseResult =>
{
    var file = parseResult.GetValue(fpFileArg)!;
    var start = parseResult.GetValue(regionStartOpt);
    var end = parseResult.GetValue(regionEndOpt);
    var cds = parseResult.GetValue(cdsOpt);
    Console.WriteLine(FingerprintAnalyzer.Analyze(file, start, end, cds: cds));
});
rootCmd.Subcommands.Add(fpCmd);

// --- msa ---
// Star alignment against a hub: every reference is globally aligned to the center sequence
// (Needleman-Wunsch, BLOSUM62), then per-hub-position residue tallies answer "what do the
// references put on this column" — the cross-reference invariant-site statistic (BK-15).
var msaCmd = new Command("msa", "Star-alignment conservation profile (hub vs reference panel)");
var msaCenterArg = new Argument<string>("center-file") { Description = "Hub sequence (protein FASTA; first record used)" };
var msaRefsArg = new Argument<string>("refs-file") { Description = "Reference panel (multi-record protein FASTA)" };
var msaGapOpenOpt = new Option<int>("--gap-open") { DefaultValueFactory = _ => 11, Description = "Gap open penalty (BLOSUM62 convention)" };
var msaGapExtOpt = new Option<int>("--gap-extend") { DefaultValueFactory = _ => 1, Description = "Gap extend penalty" };
var msaBottomOpt = new Option<int>("--bottom") { DefaultValueFactory = _ => 20, Description = "Show the N least-conserved positions" };
var msaFullOpt = new Option<bool>("--full") { Description = "Print every hub position" };
msaCmd.Arguments.Add(msaCenterArg);
msaCmd.Arguments.Add(msaRefsArg);
msaCmd.Options.Add(msaGapOpenOpt);
msaCmd.Options.Add(msaGapExtOpt);
msaCmd.Options.Add(msaBottomOpt);
msaCmd.Options.Add(msaFullOpt);
msaCmd.SetAction(parseResult =>
{
    var centerFile = parseResult.GetValue(msaCenterArg)!;
    var refsFile = parseResult.GetValue(msaRefsArg)!;
    var gapOpen = parseResult.GetValue(msaGapOpenOpt);
    var gapExt = parseResult.GetValue(msaGapExtOpt);
    var bottom = parseResult.GetValue(msaBottomOpt);
    var full = parseResult.GetValue(msaFullOpt);
    Console.WriteLine(StarAlignAnalyzer.Analyze(centerFile, refsFile, gapOpen, gapExt, bottom, full));
});
rootCmd.Subcommands.Add(msaCmd);

// --- morph-stem ---
var msCmd = new Command("morph-stem", "Stem-suffix decomposition for motif discovery (via BPE tokenization)");
var msFileArg = new Argument<string>("file") { Description = "FASTA/FASTQ file path" };
var msVocabOpt = new Option<int>("--vocab-size", "-v") { DefaultValueFactory = _ => 64, Description = "BPE vocabulary size" };
var msMinOccOpt = new Option<int>("--min-occurrence", "-m") { DefaultValueFactory = _ => 3, Description = "Minimum stem occurrence" };
var msMinStemOpt = new Option<int>("--min-stem", "-l") { DefaultValueFactory = _ => 2, Description = "Minimum stem length" };
var msTopOpt = new Option<int>("--top", "-n") { DefaultValueFactory = _ => 20, Description = "Number of top results" };
msCmd.Arguments.Add(msFileArg);
msCmd.Options.Add(msVocabOpt);
msCmd.Options.Add(msMinOccOpt);
msCmd.Options.Add(msMinStemOpt);
msCmd.Options.Add(msTopOpt);
msCmd.Options.Add(regionStartOpt);
msCmd.Options.Add(regionEndOpt);
msCmd.Options.Add(cdsOpt);
msCmd.SetAction(parseResult =>
{
    var file = parseResult.GetValue(msFileArg)!;
    var vocab = parseResult.GetValue(msVocabOpt);
    var minOcc = parseResult.GetValue(msMinOccOpt);
    var minStem = parseResult.GetValue(msMinStemOpt);
    var topN = parseResult.GetValue(msTopOpt);
    var start = parseResult.GetValue(regionStartOpt);
    var end = parseResult.GetValue(regionEndOpt);
    var cds = parseResult.GetValue(cdsOpt);
    Console.WriteLine(MorphStemAnalyzer.Analyze(file, vocab, minOcc, minStem, topN, start, end, cds: cds));
});
rootCmd.Subcommands.Add(msCmd);

// --- seq-diff ---
// Default = anchor-based indel-tolerant diff (AnchorDiff). Use --simple for the legacy
// positional comparison, which is exact for equal-length sequences with substitutions only but
// collapses once an indel shifts everything downstream.
var sdCmd = new Command("seq-diff", "Compare two sequences (default: anchor-based indel-tolerant diff)");
var sdFileAArg = new Argument<string>("file-a") { Description = "First FASTA/FASTQ file" };
var sdFileBArg = new Argument<string?>("file-b")
{
    Description = "Second FASTA/FASTQ file (optional positional; omit for self-comparison)",
    Arity = ArgumentArity.ZeroOrOne,
};
var sdFileBOpt = new Option<string?>("--file-b", "-b") { Description = "Second file (same as the positional file-b; pick one form)" };
var sdCtxOpt = new Option<int>("--context", "-c") { DefaultValueFactory = _ => 10, Description = "Context bases around differences (simple mode only)" };
var sdTransOpt = new Option<bool>("--translate", "-t") { DefaultValueFactory = _ => false, Description = "Compare translated protein sequences" };
var sdSimpleOpt = new Option<bool>("--simple") { DefaultValueFactory = _ => false, Description = "Use positional comparison (no indel tolerance)" };
var sdMinAnchorOpt = new Option<int>("--min-anchor") { DefaultValueFactory = _ => 16, Description = "Min anchor length for anchor diff (default mode). Lower = more sensitive, slower" };
sdCmd.Arguments.Add(sdFileAArg);
sdCmd.Arguments.Add(sdFileBArg);
sdCmd.Options.Add(sdFileBOpt);
sdCmd.Options.Add(sdCtxOpt);
sdCmd.Options.Add(sdTransOpt);
sdCmd.Options.Add(sdSimpleOpt);
sdCmd.Options.Add(sdMinAnchorOpt);
sdCmd.Options.Add(regionStartOpt);
sdCmd.Options.Add(regionEndOpt);
sdCmd.Options.Add(cdsOpt);
sdCmd.SetAction(parseResult =>
{
    var fileA = parseResult.GetValue(sdFileAArg)!;
    var fileB = parseResult.GetValue(sdFileBArg) ?? parseResult.GetValue(sdFileBOpt);
    var ctx = parseResult.GetValue(sdCtxOpt);
    var start = parseResult.GetValue(regionStartOpt);
    var end = parseResult.GetValue(regionEndOpt);
    var cds = parseResult.GetValue(cdsOpt);
    var translate = parseResult.GetValue(sdTransOpt);
    var simple = parseResult.GetValue(sdSimpleOpt);
    var minAnchor = parseResult.GetValue(sdMinAnchorOpt);
    Console.WriteLine(SequenceDiffAnalyzer.Analyze(fileA, fileB, ctx, start, end, cds, translate, simple, minAnchor));
});
rootCmd.Subcommands.Add(sdCmd);

// --- seq-align ---
// Smith-Waterman optimal local alignment. Where seq-diff's exact anchors fail (remote
// homology, ~30-90% identity), the graded substitution matrix still accumulates signal —
// every column contributes, mismatches inside conserved regions included. Pairs with the
// online blast: BLAST searches a database; seq-align confirms a specific pair offline.
var saCmd = new Command("seq-align", "Optimal local alignment of two sequences (Smith-Waterman; BLOSUM62 for proteins, +5/-4 for DNA)");
var saFileAArg = new Argument<string>("file-a") { Description = "First FASTA/FASTQ file" };
// ZeroOrOne is explicit: without it the default arity for a reference-typed argument is
// ExactlyOne, which made "seq-align A -b B" fail with "required argument 'file-b' missing"
// even though the option form supplied the value.
var saFileBArg = new Argument<string?>("file-b")
{
    Description = "Second FASTA/FASTQ file (optional positional; omit for self-alignment)",
    Arity = ArgumentArity.ZeroOrOne,
};
var saFileBOpt = new Option<string?>("--file-b", "-b") { Description = "Second file (same as the positional file-b; pick one form)" };
var saMatrixOpt = new Option<string>("--matrix", "-m") { DefaultValueFactory = _ => "auto", Description = "Scoring matrix: auto | blosum62 | dna" };
var saGapOpenOpt = new Option<int>("--gap-open") { DefaultValueFactory = _ => 0, Description = "Gap open penalty (0 = matrix default: blosum62 11, dna 5)" };
var saGapExtendOpt = new Option<int>("--gap-extend") { DefaultValueFactory = _ => 0, Description = "Gap extend penalty (0 = matrix default: blosum62 1, dna 2)" };
var saMaxHspOpt = new Option<int>("--max-hsp") { DefaultValueFactory = _ => 1, Description = "Top-N non-overlapping local alignments (Waterman-Eggert; >1 = domain-architecture comparison)" };
saCmd.Arguments.Add(saFileAArg);
saCmd.Arguments.Add(saFileBArg);
saCmd.Options.Add(saFileBOpt);
saCmd.Options.Add(saMatrixOpt);
saCmd.Options.Add(saGapOpenOpt);
saCmd.Options.Add(saGapExtendOpt);
saCmd.Options.Add(saMaxHspOpt);
saCmd.Options.Add(regionStartOpt);
saCmd.Options.Add(regionEndOpt);
saCmd.SetAction(parseResult =>
{
    var fileA = parseResult.GetValue(saFileAArg)!;
    var fileB = parseResult.GetValue(saFileBArg) ?? parseResult.GetValue(saFileBOpt);
    var matrix = parseResult.GetValue(saMatrixOpt);
    var gapOpen = parseResult.GetValue(saGapOpenOpt);
    var gapExtend = parseResult.GetValue(saGapExtendOpt);
    var maxHsp = parseResult.GetValue(saMaxHspOpt);
    var start = parseResult.GetValue(regionStartOpt);
    var end = parseResult.GetValue(regionEndOpt);
    Console.WriteLine(AlignAnalyzer.Analyze(fileA, fileB, matrix, gapOpen, gapExtend, start, end, maxHsp));
});
rootCmd.Subcommands.Add(saCmd);

// --- locate ---
var locCmd = new Command("locate", "Locate an amino acid position in a DNA/RNA sequence");
var locFileArg = new Argument<string>("file") { Description = "FASTA/FASTQ file path" };
var locAaOpt = new Option<int>("--aa", "-a") { Description = "Amino acid position (1-based)" };
var locCtxOpt = new Option<int>("--context", "-c") { DefaultValueFactory = _ => 5, Description = "Context codons around target" };
locCmd.Arguments.Add(locFileArg);
locCmd.Options.Add(locAaOpt);
locCmd.Options.Add(locCtxOpt);
locCmd.Options.Add(regionStartOpt);
locCmd.Options.Add(regionEndOpt);
locCmd.Options.Add(cdsOpt);
locCmd.SetAction(parseResult =>
{
    var file = parseResult.GetValue(locFileArg)!;
    var aa = parseResult.GetValue(locAaOpt);
    var ctx = parseResult.GetValue(locCtxOpt);
    var start = parseResult.GetValue(regionStartOpt);
    var end = parseResult.GetValue(regionEndOpt);
    var cds = parseResult.GetValue(cdsOpt);
    Console.WriteLine(LocateAnalyzer.Analyze(file, aa, ctx, start, end, cds: cds));
});
rootCmd.Subcommands.Add(locCmd);

// --- report ---
var rptCmd = new Command("report", "One-command comprehensive sequence analysis report");
var rptFileArg = new Argument<string>("file") { Description = "FASTA/FASTQ file path" };
rptCmd.Arguments.Add(rptFileArg);
rptCmd.Options.Add(regionStartOpt);
rptCmd.Options.Add(regionEndOpt);
rptCmd.Options.Add(cdsOpt);
rptCmd.SetAction(parseResult =>
{
    var file = parseResult.GetValue(rptFileArg)!;
    var start = parseResult.GetValue(regionStartOpt);
    var end = parseResult.GetValue(regionEndOpt);
    var cds = parseResult.GetValue(cdsOpt);
    Console.WriteLine(ReportAnalyzer.Analyze(file, start, end, cds: cds));
});
rootCmd.Subcommands.Add(rptCmd);

// --- validate-mutation ---
var mutCmd = new Command("validate-mutation", "Validate mutation coding status and translation impact");
var mutFileArg = new Argument<string>("file") { Description = "FASTA file (genome, transcript, or CDS)" };
var mutPosOpt = new Option<int>("--pos", "-p") { Description = "Mutation position (1-based)" };
var mutRefOpt = new Option<string>("--ref", "-r") { Description = "Reference base" };
var mutAltOpt = new Option<string>("--alt", "-a") { Description = "Alternate base" };
var mutGeneOpt = new Option<string>("--gene", "-g") { Description = "Gene symbol (e.g. TP53) — requires --protein" };
var mutProteinOpt = new Option<string>("--protein", "-x") { Description = "Protein change (e.g. R175H) — requires --gene" };
mutCmd.Arguments.Add(mutFileArg);
mutCmd.Options.Add(mutPosOpt);
mutCmd.Options.Add(mutRefOpt);
mutCmd.Options.Add(mutAltOpt);
mutCmd.Options.Add(mutGeneOpt);
mutCmd.Options.Add(mutProteinOpt);
mutCmd.Options.Add(regionStartOpt);
mutCmd.Options.Add(regionEndOpt);
mutCmd.Options.Add(cdsOpt);
mutCmd.Options.Add(tableOpt);
mutCmd.SetAction(parseResult =>
{
    var file = parseResult.GetValue(mutFileArg)!;
    var pos = parseResult.GetValue(mutPosOpt);
    var r = parseResult.GetValue(mutRefOpt);
    var a = parseResult.GetValue(mutAltOpt);
    var gene = parseResult.GetValue(mutGeneOpt);
    var protein = parseResult.GetValue(mutProteinOpt);
    var start = parseResult.GetValue(regionStartOpt);
    var end = parseResult.GetValue(regionEndOpt);
    var cds = parseResult.GetValue(cdsOpt);
    var table = parseResult.GetValue(tableOpt);

    if (gene is not null && protein is not null)
    {
        Console.WriteLine(MutationAnalyzer.AnalyzeByProtein(file, gene, protein, start, end, cds, table));
    }
    else if (pos > 0 && r is { Length: 1 } && a is { Length: 1 })
    {
        Console.WriteLine(MutationAnalyzer.Analyze(file, [pos], [r[0]], [a[0]], start, end, cds, table));
    }
    else
    {
        Console.Error.WriteLine("Usage:");
        Console.Error.WriteLine("  --pos <n> --ref <base> --alt <base>   Manual SNV coordinates");
        Console.Error.WriteLine("  --gene <symbol> --protein <change>    Protein change (e.g. --gene TP53 --protein R175H)");
        Console.Error.WriteLine("  Both modes require --cds");
    }
});
rootCmd.Subcommands.Add(mutCmd);

// --- blast-submit ---
// NCBI BLAST async job model: submit → (poll) → fetch, keyed by an RID. The three commands are
// deliberately separate so a user (or AI Agent) can submit, go do something else, and fetch later —
// possibly from a fresh process. Polling cadence (>=60s/RID per NCBI policy) is the caller's job.
var blastSubmitCmd = new Command("blast-submit", "Submit a query to NCBI BLAST, return the RID");
var blastProgramArg = new Argument<string>("program") { Description = "BLAST program: blastn, blastp, blastx, tblastn, tblastx" };
var blastDbArg = new Argument<string>("database") { Description = "NCBI database, e.g. nr, nt, refseq_rna, swissprot" };
var blastQueryOpt = new Option<string>("--query", "-q") { Description = "Query: FASTA file path OR bare sequence letters (required)" };
var blastExpectOpt = new Option<double>("--expect", "-e") { DefaultValueFactory = _ => 10.0, Description = "Expect value threshold" };
var blastHitlistOpt = new Option<int>("--hitlist", "-l") { DefaultValueFactory = _ => 50, Description = "Max hits retained (HITLIST_SIZE)" };
var blastAlignOpt = new Option<int>("--alignments") { DefaultValueFactory = _ => 50, Description = "Alignments shown in report" };
var blastDescOpt = new Option<int>("--descriptions") { DefaultValueFactory = _ => 50, Description = "One-line descriptions shown in report" };
var blastEntrezOpt = new Option<string?>("--entrez-query") { Description = "ENTREZ filter, e.g. \"Homo sapiens[Organism]\"" };
var blastSubmitTimeoutOpt = new Option<int>("--timeout") { DefaultValueFactory = _ => 300, Description = "HTTP timeout in seconds (aligned with fetch-seq)" };
blastSubmitCmd.Arguments.Add(blastProgramArg);
blastSubmitCmd.Arguments.Add(blastDbArg);
blastSubmitCmd.Options.Add(blastQueryOpt);
blastSubmitCmd.Options.Add(blastExpectOpt);
blastSubmitCmd.Options.Add(blastHitlistOpt);
blastSubmitCmd.Options.Add(blastAlignOpt);
blastSubmitCmd.Options.Add(blastDescOpt);
blastSubmitCmd.Options.Add(blastEntrezOpt);
blastSubmitCmd.Options.Add(blastSubmitTimeoutOpt);
blastSubmitCmd.SetAction(async (parseResult, token) =>
{
    var program = parseResult.GetValue(blastProgramArg)!;
    var db = parseResult.GetValue(blastDbArg)!;
    var queryRaw = parseResult.GetValue(blastQueryOpt);
    var expect = parseResult.GetValue(blastExpectOpt);
    var hitlist = parseResult.GetValue(blastHitlistOpt);
    var alignments = parseResult.GetValue(blastAlignOpt);
    var descriptions = parseResult.GetValue(blastDescOpt);
    var entrez = parseResult.GetValue(blastEntrezOpt);
    var timeout = parseResult.GetValue(blastSubmitTimeoutOpt);

    if (string.IsNullOrWhiteSpace(queryRaw))
    {
        Console.Error.WriteLine("Error: --query is required (FASTA file path or bare sequence).");
        return;
    }

    // If the argument names an existing file, send its contents verbatim (preserves the original
    // FASTA text without the byte[] round-trip through FastaReader). Otherwise treat it as a raw
    // sequence string.
    var query = File.Exists(queryRaw) ? File.ReadAllText(queryRaw) : queryRaw;

    var service = CreateBlastService(timeout);
    string rid;
    try
    {
        rid = await service.SubmitAsync(new BlastRequest
        {
            Program = program,
            Database = db,
            Query = query,
            Expect = expect,
            HitlistSize = hitlist,
            Alignments = alignments,
            Descriptions = descriptions,
            EntrezQuery = entrez,
        }, token);
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"Error: {ex.Message}");
        return;
    }

    Console.WriteLine($"RID: {rid}");
    Console.WriteLine();
    Console.WriteLine($"Program:     {program}");
    Console.WriteLine($"Database:    {db}");
    Console.WriteLine($"Expect:      {expect}");
    Console.WriteLine($"Hitlist:     {hitlist}");
    Console.WriteLine();
    Console.WriteLine($"Next: poll status in >=60s with");
    Console.WriteLine($"  braidkit blast-status {rid}");
});
rootCmd.Subcommands.Add(blastSubmitCmd);

// --- blast-status ---
var blastStatusCmd = new Command("blast-status", "Poll an NCBI BLAST job status by RID");
var blastRidArg = new Argument<string>("rid") { Description = "Request ID returned by blast-submit" };
blastStatusCmd.Arguments.Add(blastRidArg);
blastStatusCmd.SetAction(async (parseResult, token) =>
{
    var rid = parseResult.GetValue(blastRidArg)!;
    var service = CreateBlastService();

    BlastStatus status;
    try
    {
        status = await service.GetStatusAsync(rid, token);
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"Error: {ex.Message}");
        return;
    }

    Console.WriteLine(status.ToString().ToUpperInvariant());
    // NCBI policy: poll no single RID more often than once a minute. Remind the caller.
    Console.Error.WriteLine($"(NCBI policy: wait >=60s before polling {rid} again.)");
    if (status == BlastStatus.Ready)
    {
        Console.WriteLine($"Ready — retrieve the report with:");
        Console.WriteLine($"  braidkit blast-fetch {rid}");
    }
    else if (status == BlastStatus.Failed)
    {
        Console.Error.WriteLine("Search failed; resubmit with blast-submit.");
    }
    else if (status == BlastStatus.Unknown)
    {
        Console.Error.WriteLine("RID unknown or expired. A fresh RID may need a minute to propagate; otherwise resubmit.");
    }
});
rootCmd.Subcommands.Add(blastStatusCmd);

// --- blast-fetch ---
var blastFetchCmd = new Command("blast-fetch", "Retrieve a finished NCBI BLAST report (Text format)");
var blastFetchTimeoutOpt = new Option<int>("--timeout") { DefaultValueFactory = _ => 300, Description = "HTTP timeout in seconds (large hitlists can be slow)" };
blastFetchCmd.Arguments.Add(blastRidArg);  // reuse the same Argument instance
blastFetchCmd.Options.Add(blastFetchTimeoutOpt);
blastFetchCmd.SetAction(async (parseResult, token) =>
{
    var rid = parseResult.GetValue(blastRidArg)!;
    var timeout = parseResult.GetValue(blastFetchTimeoutOpt);
    var service = CreateBlastService(timeout);

    string report;
    try
    {
        report = await service.FetchAsync(rid, token);
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"Error: {ex.Message}");
        return;
    }

    if (string.IsNullOrWhiteSpace(report))
    {
        Console.Error.WriteLine($"Empty report for RID {rid}. Is it READY? Check with: braidkit blast-status {rid}");
        return;
    }
    Console.Write(report);
});
rootCmd.Subcommands.Add(blastFetchCmd);

// --- clinvar-search ---
// ClinVar clinical variant interpretations. Complements validate-mutation: after validating the
// coding effect of a variant, this answers "is it clinically pathogenic, and for which diseases?".
var clinvarSearchCmd = new Command("clinvar-search", "Search ClinVar for clinical variant interpretations");
var cvQueryArg = new Argument<string>("query") { Description = "ClinVar query, e.g. \"TP53 R175H\", \"BRCA1 c.5266dupC\"" };
var cvMaxOpt = new Option<int>("--max", "-m") { DefaultValueFactory = _ => 20, Description = "Maximum results" };
var cvSortOpt = new Option<string?>("--sort", "-s") { Description = "Sort key (e.g. relevance, last_evaluated)" };
var cvOffsetOpt = new Option<int>("--offset") { DefaultValueFactory = _ => 0, Description = "Result offset for pagination" };
clinvarSearchCmd.Arguments.Add(cvQueryArg);
clinvarSearchCmd.Options.Add(cvMaxOpt);
clinvarSearchCmd.Options.Add(cvSortOpt);
clinvarSearchCmd.Options.Add(cvOffsetOpt);
clinvarSearchCmd.SetAction(async (parseResult, token) =>
{
    var query = parseResult.GetValue(cvQueryArg)!;
    var max = parseResult.GetValue(cvMaxOpt);
    var sort = parseResult.GetValue(cvSortOpt);
    var offset = parseResult.GetValue(cvOffsetOpt);

    var service = CreateClinVarService();
    ClinVarSearchResult result;
    try
    {
        result = await service.SearchAsync(new ClinVarRequest
        {
            Query = query,
            MaxResults = max,
            Sort = sort,
            Offset = offset,
        }, token);
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"Error: {ex.Message}");
        return;
    }

    if (result.Records.Count == 0)
    {
        Console.Error.WriteLine("No ClinVar variants found.");
        return;
    }

    Console.WriteLine($"Found {result.TotalCount} variants (showing {result.Records.Count})\n");
    for (int i = 0; i < result.Records.Count; i++)
    {
        var r = result.Records[i];
        Console.WriteLine($"{i + 1}. {r.VariationId}");
        if (r.Title is not null) Console.WriteLine($"   Title:     {r.Title}");
        if (r.GeneSymbol is not null) Console.WriteLine($"   Gene:      {r.GeneSymbol}");
        if (r.ProteinChange is not null) Console.WriteLine($"   Protein:   {r.ProteinChange}");
        if (r.CdnaChange is not null) Console.WriteLine($"   cDNA:      {r.CdnaChange}");
        if (r.ClinicalSignificance is not null) Console.WriteLine($"   ClinSig:   {r.ClinicalSignificance}");
        if (r.ReviewStatus is not null) Console.WriteLine($"   Review:    {r.ReviewStatus}");
        if (r.Conditions.Count > 0) Console.WriteLine($"   Conditions:{string.Join("; ", r.Conditions)}");
        if (r.Chromosome is not null)
            Console.WriteLine($"   Location:  {r.Assembly ?? "?"}, chr{r.Chromosome}:{r.Start}-{r.Stop}");
        if (r.Url is not null) Console.WriteLine($"   URL:       {r.Url}");
        Console.WriteLine();
    }
});
rootCmd.Subcommands.Add(clinvarSearchCmd);

// --- clinvar-fetch ---
var clinvarFetchCmd = new Command("clinvar-fetch", "Fetch a single ClinVar variant by its variation ID");
var cvIdArg = new Argument<string>("variation-id") { Description = "ClinVar variation UID (e.g. 1277778)" };
clinvarFetchCmd.Arguments.Add(cvIdArg);
clinvarFetchCmd.SetAction(async (parseResult, token) =>
{
    var id = parseResult.GetValue(cvIdArg)!;
    var service = CreateClinVarService();

    ClinVarRecord? record;
    try
    {
        record = await service.FetchAsync(id, token);
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"Error: {ex.Message}");
        return;
    }

    if (record is null)
    {
        Console.Error.WriteLine($"ClinVar variant not found: {id}");
        return;
    }
    Console.WriteLine(record);
});
rootCmd.Subcommands.Add(clinvarFetchCmd);

// --- helpers ---
// A fresh HttpClientHandler per invocation; ServiceFactory stacks NcbiHttpHandler (retry + API
// key) on top for ncbi, and wraps the same handler directly for the other databases.
static ISequenceService? CreateService(string db) => ServiceFactory.Create(db, new HttpClientHandler());

// Handler overload + explicit timeout (mirrors fetch-seq): BLAST endpoints are slow, and the
// handler wrap gives submit the long-URL POST fallback (queries ride in the GET URL otherwise).
static IBlastService CreateBlastService(int timeoutSec = 300) => ServiceFactory.CreateBlastService(
    new HttpClientHandler(), TimeSpan.FromSeconds(Math.Max(1, timeoutSec)));

// ClinVar also hits E-utilities — use the handler overload so it gets retry + NCBI_API_KEY too.
static IClinVarService CreateClinVarService() => ServiceFactory.CreateClinVarService(new HttpClientHandler());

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
