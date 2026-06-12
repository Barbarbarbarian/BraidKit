using BraidKit.Core.DataSource;

namespace BraidKit.Tests.DataSource;

public class SeqRecordTests
{
    [Fact]
    public void ToString_ContainsAllFields()
    {
        var record = new SeqRecord
        {
            Accession = "NM_001256799",
            Name = "TP53",
            Description = "tumor protein p53",
            Organism = "Homo sapiens",
            Length = 2629,
            SequenceType = "mRNA",
            Url = "https://www.ncbi.nlm.nih.gov/nuccore/NM_001256799",
            Database = "ncbi",
        };

        var str = record.ToString();
        Assert.Contains("NM_001256799", str);
        Assert.Contains("TP53", str);
        Assert.Contains("Homo sapiens", str);
        Assert.Contains("2,629", str);
        Assert.Contains("mRNA", str);
        Assert.Contains("ncbi", str);
    }

    [Fact]
    public void ToString_MinimalFields()
    {
        var record = new SeqRecord
        {
            Accession = "P04637",
            Database = "uniprot",
            Length = 393,
        };

        var str = record.ToString();
        Assert.Contains("P04637", str);
        Assert.Contains("393", str);
    }
}

public class SeqSearchRequestTests
{
    [Fact]
    public void DefaultValues()
    {
        var req = new SeqSearchRequest
        {
            Query = "TP53",
            Database = "ncbi",
        };

        Assert.Equal(20, req.MaxResults);
        Assert.Null(req.Organism);
    }
}
