namespace DedupTool;

using System.Globalization;

/// <summary>
/// Suppresses duplicate documents while preserving complete top-level families.
/// </summary>
public static class Deduper
{
    public static DedupResult Run(Batch batch)
    {
        var byId = new Dictionary<string, Document>();
        foreach (var d in batch.Documents)
        {
            if (string.IsNullOrEmpty(d.DocId))
            {
                throw new InvalidDataException("Every document must have a non-empty docId.");
            }
            if (!byId.TryAdd(d.DocId, d))
            {
                throw new InvalidDataException($"Duplicate docId '{d.DocId}' found in the batch.");
            }
        }

        var documents = batch.Documents
            .OrderBy(d => d.DocId, StringComparer.Ordinal)
            .ToList();

        foreach (var d in documents)
        {
            if (d.DocType == "attachment")
            {
                if (d.ParentId == null || !byId.ContainsKey(d.ParentId))
                {
                    throw new InvalidDataException(
                        $"Attachment '{d.DocId}' must reference a parent in the same batch.");
                }
            }
            else if (d.DocType != "email" && d.DocType != "loose")
            {
                throw new InvalidDataException(
                    $"Document '{d.DocId}' has unsupported docType '{d.DocType}'.");
            }
        }

        var emailRepresentatives = new Dictionary<string, string>(StringComparer.Ordinal);
        var seenEmails = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var email in documents.Where(d => d.DocType == "email"))
        {
            var key = EmailKey(email);
            if (!seenEmails.TryGetValue(key, out var representativeId))
            {
                seenEmails.Add(key, email.DocId);
                representativeId = email.DocId;
            }
            emailRepresentatives[email.DocId] = representativeId;
        }

        var seenLooses = new HashSet<string>(StringComparer.Ordinal);
        var seenAttachments = new HashSet<string>(StringComparer.Ordinal);
        var attachmentRepresentativeByHash = new Dictionary<string, string>(StringComparer.Ordinal);
        var attachmentRepresentatives = new Dictionary<string, string>(StringComparer.Ordinal);
        var rows = new List<LoadFileRow>();
        var suppressed = 0;

        foreach (var d in documents)
        {
            if (d.DocType == "email")
            {
                if (emailRepresentatives[d.DocId] != d.DocId)
                {
                    suppressed++;
                    continue;
                }

                rows.Add(CreateRow(d, d.DocId, d.DocId, byId, ""));
                continue;
            }

            if (d.DocType == "loose")
            {
                if (!seenLooses.Add(d.Sha256))
                {
                    suppressed++;
                    continue;
                }

                rows.Add(CreateRow(d, d.DocId, d.DocId, byId, ""));
                continue;
            }

            if (!seenAttachments.Add(d.Sha256))
            {
                suppressed++;
                if (attachmentRepresentativeByHash.TryGetValue(d.Sha256, out var representativeId))
                {
                    attachmentRepresentatives[d.DocId] = representativeId;
                }
                continue;
            }

            attachmentRepresentativeByHash[d.Sha256] = d.DocId;
            attachmentRepresentatives[d.DocId] = d.DocId;

            var top = ResolveTop(d, byId);
            var familyId = top.DocId;
            if (top.DocType == "email"
                && emailRepresentatives.TryGetValue(top.DocId, out var canonicalEmailId))
            {
                familyId = canonicalEmailId;
            }

            var parentId = d.ParentId ?? "";
            if (d.ParentId != null
                && emailRepresentatives.TryGetValue(d.ParentId, out var canonicalParentId))
            {
                parentId = canonicalParentId;
            }
            else if (d.ParentId != null
                && attachmentRepresentatives.TryGetValue(d.ParentId, out var attachmentParentId))
            {
                parentId = attachmentParentId;
            }

            rows.Add(CreateRow(d, d.DocId, familyId, byId, parentId));
        }

        rows.Sort((left, right) => StringComparer.Ordinal.Compare(left.DocId, right.DocId));
        return new DedupResult(rows, suppressed);
    }

    private static LoadFileRow CreateRow(
        Document document,
        string docId,
        string familyId,
        IReadOnlyDictionary<string, Document> byId,
        string parentId)
    {
        var sentDate = "";
        if (document.DocType == "email")
        {
            sentDate = FormatUtc(document.SentDate);
        }
        else if (document.DocType == "attachment")
        {
            var top = ResolveTop(document, byId);
            sentDate = top.DocType == "email"
                ? FormatUtc(top.SentDate)
                : "";
        }

        return new LoadFileRow
        {
            DocId = docId,
            FamilyId = familyId,
            ParentId = parentId,
            Custodian = document.Custodian,
            DocType = document.DocType,
            FileName = document.FileName,
            SentDate = sentDate,
            Hash = document.Sha256,
        };
    }

    private static Document ResolveTop(
        Document document,
        IReadOnlyDictionary<string, Document> byId)
    {
        var current = document;
        var visited = new HashSet<string>(StringComparer.Ordinal);

        while (current.ParentId != null)
        {
            if (!visited.Add(current.DocId))
            {
                throw new InvalidDataException(
                    $"Parent chain for document '{document.DocId}' contains a cycle.");
            }

            if (!byId.TryGetValue(current.ParentId, out var parent))
            {
                throw new InvalidDataException(
                    $"Document '{current.DocId}' references missing parent '{current.ParentId}'.");
            }

            current = parent;
        }

        return current;
    }

    private static string EmailKey(Document email)
    {
        var sentDate = "";
        if (DateTimeOffset.TryParse(
                email.SentDate,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.AssumeUniversal,
                out var offset))
        {
            sentDate = offset.UtcDateTime.ToString(
                "yyyy-MM-dd'T'HH:mm:ss",
                CultureInfo.InvariantCulture);
        }
        else
        {
            sentDate = email.SentDate?.Trim() ?? "";
        }

        var from = email.From?.Trim().ToUpperInvariant() ?? "";
        var recipients = (email.To ?? new List<string>())
            .Where(recipient => !string.IsNullOrWhiteSpace(recipient))
            .Select(recipient => recipient.Trim().ToUpperInvariant())
            .Distinct(StringComparer.Ordinal)
            .OrderBy(recipient => recipient, StringComparer.Ordinal);
        var subject = email.Subject?.Trim().ToUpperInvariant() ?? "";
        var body = NormalizeText(email.Body);

        return string.Join("\u001f",
            sentDate,
            from,
            string.Join(",", recipients),
            subject,
            body);
    }

    private static string NormalizeText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return "";
        }

        return text
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Trim();
    }

    private static string FormatUtc(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "";
        }

        if (!DateTimeOffset.TryParse(
                value,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.AssumeUniversal,
                out var offset))
        {
            throw new InvalidDataException(
                $"Email sentDate '{value}' is not a valid ISO 8601 date.");
        }

        return offset.UtcDateTime.ToString(
            "yyyy-MM-dd'T'HH:mm:ss'Z'",
            CultureInfo.InvariantCulture);
    }
}
