using System.Text;

namespace DedupTool;

/// <summary>
/// Writes the load file consumed by the review platform ingest job.
/// Column order is fixed. Do not change without coordinating with the ingest team.
/// </summary>
public static class LoadFileWriter
{
    public const string Header = "DocID,FamilyID,ParentID,Custodian,DocType,FileName,SentDate,Hash";

    public static string ToCsv(IEnumerable<LoadFileRow> rows)
    {
        var sb = new StringBuilder();
        sb.Append(Header).Append('\n');
        foreach (var r in rows)
        {
            sb.AppendJoin(',', new[]
            {
                EscapeCsv(r.DocId),
                EscapeCsv(r.FamilyId),
                EscapeCsv(r.ParentId),
                EscapeCsv(r.Custodian),
                EscapeCsv(r.DocType),
                EscapeCsv(r.FileName),
                EscapeCsv(r.SentDate),
                EscapeCsv(r.Hash),
            }).Append('\n');
        }
        return sb.ToString();
    }

    private static string EscapeCsv(string value)
    {
        if (value.IndexOfAny(new[] { ',', '"', '\r', '\n' }) < 0)
        {
            return value;
        }

        return '"' + value.Replace("\"", "\"\"", StringComparison.Ordinal) + '"';
    }

    public static void Write(string path, IEnumerable<LoadFileRow> rows)
    {
        File.WriteAllText(path, ToCsv(rows));
    }
}
