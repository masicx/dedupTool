using DedupTool;
using Xunit;

namespace DedupTool.Tests;

public class DeduperTests
{
    private static Document Loose(string id, string custodian, string hash) => new()
    {
        DocId = id, Custodian = custodian, DocType = "loose", FileName = id + ".txt", Sha256 = hash, SizeBytes = 10,
    };

    [Fact]
    public void IdenticalLooseDocuments_SecondIsSuppressed()
    {
        var batch = new Batch
        {
            Documents = new() { Loose("A", "c1", "h1"), Loose("B", "c2", "h1") },
        };

        var result = Deduper.Run(batch);

        Assert.Single(result.Rows);
        Assert.Equal("A", result.Rows[0].DocId);
        Assert.Equal(1, result.Suppressed);
    }

    [Fact]
    public void DistinctDocuments_AllKept()
    {
        var batch = new Batch
        {
            Documents = new() { Loose("A", "c1", "h1"), Loose("B", "c1", "h2") },
        };

        var result = Deduper.Run(batch);

        Assert.Equal(2, result.Rows.Count);
        Assert.Equal(0, result.Suppressed);
    }

    [Fact]
    public void LoadFile_StartsWithFixedHeader()
    {
        var csv = LoadFileWriter.ToCsv(Array.Empty<LoadFileRow>());

        Assert.StartsWith("DocID,FamilyID,ParentID,Custodian,DocType,FileName,SentDate,Hash", csv);
    }

    private static Document Email(
        string id,
        string custodian,
        string sentDate,
        string from,
        string[] to,
        string subject,
        string body,
        string hash)
        => new()
        {
            DocId = id,
            Custodian = custodian,
            DocType = "email",
            FileName = id + ".eml",
            Sha256 = hash,
            SentDate = sentDate,
            From = from,
            To = to.ToList(),
            Subject = subject,
            Body = body,
        };

    private static Document Attachment(
        string id,
        string custodian,
        string parentId,
        string hash,
        string fileName)
        => new()
        {
            DocId = id,
            Custodian = custodian,
            DocType = "attachment",
            ParentId = parentId,
            FileName = fileName,
            Sha256 = hash,
        };

    [Fact]
    public void CrossMailboxEmailCopies_AreOneFamilyWithAttachments()
    {
        var batch = new Batch
        {
            Documents = new()
            {
                Email("DOC-2", "recipient", "2024-03-05T19:22:00Z",
                    "John.Smith@example.com", new[] { "maria.lee@example.com" },
                    "Q3 budget review", "Hi Maria,\r\n\r\nThanks,\rJohn", "h9"),
                Attachment("ATT-2", "recipient", "DOC-2", "h2", "second.pdf"),
                Email("DOC-1", "sender", "2024-03-05T14:22:00-05:00",
                    "john.smith@example.com", new[] { "maria.lee@example.com" },
                    "Q3 budget review", "Hi Maria,\n\nThanks,\nJohn", "h8"),
                Attachment("ATT-1", "sender", "DOC-1", "h1", "first.xlsx"),
            },
        };

        var result = Deduper.Run(batch);

        Assert.Equal(1, result.Suppressed);
        Assert.Equal(3, result.Rows.Count);
        Assert.Equal("DOC-1", Assert.Single(result.Rows, row => row.DocType == "email").DocId);
        Assert.All(result.Rows.Where(row => row.DocType == "attachment"),
            row => Assert.Equal("DOC-1", row.FamilyId));
    }

    [Fact]
    public void Attachment_FamilyIdUsesTopEmailAndUtcDate()
    {
        var batch = new Batch
        {
            Documents = new()
            {
                Email("E1", "sender", "2024-03-05T14:22:00-05:00",
                    "sender@example.com", new[] { "recipient@example.com" },
                    "Subject", "Body", "e1"),
                Attachment("A1", "sender", "E1", "a1", "file.pdf"),
            },
        };

        var result = Deduper.Run(batch);

        var attachment = Assert.Single(result.Rows, row => row.DocType == "attachment");
        Assert.Equal("E1", attachment.FamilyId);
        Assert.Equal("E1", attachment.ParentId);
        Assert.Equal("2024-03-05T19:22:00Z", attachment.SentDate);
    }

    [Fact]
    public void RunningWithReorderedDocuments_DoesNotChangeRows()
    {
        var documents = new List<Document>
        {
            Loose("B", "c1", "h1"),
            Loose("A", "c2", "h1"),
        };

        var forward = Deduper.Run(new Batch { Documents = documents });
        documents.Reverse();
        var reversed = Deduper.Run(new Batch { Documents = documents });

        Assert.Equal(
            LoadFileWriter.ToCsv(forward.Rows),
            LoadFileWriter.ToCsv(reversed.Rows));
        Assert.Equal(forward.Suppressed, reversed.Suppressed);
    }

    [Fact]
    public void CsvEscapesCommaQuoteAndLineBreak()
    {
        var row = new LoadFileRow
        {
            DocId = "A",
            FamilyId = "A",
            Custodian = "Smith, John",
            FileName = "Report \"final\".txt",
        };

        var csv = LoadFileWriter.ToCsv(new[] { row });

        Assert.Contains(",\"Smith, John\",", csv);
        Assert.Contains("\"Report \"\"final\"\".txt\"", csv);
    }
}
