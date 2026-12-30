using System.Text.RegularExpressions;
using CareerPilot.Api.Data;
using CareerPilot.Api.DTOs;
using Microsoft.EntityFrameworkCore;
using UglyToad.PdfPig;

namespace CareerPilot.Api.Services;

/// <summary>
/// Auditoria determinística de PDF externo (spec 001, aprovada pelo
/// Sergio em 2026-12-30): sem LLM, sem persistir o arquivo ou o texto
/// extraído — tudo em memória durante a requisição. Checks de layout
/// são heurísticas sobre o PdfPig e vêm rotulados (heuristic: true).
/// </summary>
public interface IAtsCheckerService
{
    Task<AtsCheckerReport> AuditAsync(
        byte[] pdfBytes,
        int? jobId,
        CancellationToken cancellationToken = default);
}

/// <summary>Erro de validação da entrada não confiável, com código estável.</summary>
public sealed class AtsCheckerValidationException(string code, string message)
    : ArgumentException(message)
{
    public string Code { get; } = code;
}

public class AtsCheckerService(CareerPilotDbContext dbContext) : IAtsCheckerService
{
    public async Task<AtsCheckerReport> AuditAsync(
        byte[] pdfBytes,
        int? jobId,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<string>? keywords = null;
        if (jobId.HasValue)
        {
            var job = await dbContext.JobOffers
                .AsNoTracking()
                .FirstOrDefaultAsync(j => j.Id == jobId.Value, cancellationToken)
                ?? throw new KeyNotFoundException($"Vaga {jobId.Value} não encontrada.");
            keywords = AtsPdfAuditor.ExtractRequirementKeywords(job.RequirementsJson);
        }

        return AtsPdfAuditor.Audit(pdfBytes, keywords, jobId);
    }
}

/// <summary>
/// Núcleo puro da auditoria (testável sem banco): valida a entrada,
/// extrai texto/layout com PdfPig e aplica os checks determinísticos.
/// </summary>
public static class AtsPdfAuditor
{
    public const int MaxFileSizeBytes = 10 * 1024 * 1024;
    private const int MaxPages = 30;
    private const int MaxItems = 30;

    public static AtsCheckerReport Audit(
        byte[]? pdfBytes,
        IReadOnlyList<string>? keywords = null,
        int? jobId = null)
    {
        if (pdfBytes is null || pdfBytes.Length == 0)
        {
            throw new AtsCheckerValidationException(
                "file_required", "Envie um arquivo PDF para auditar.");
        }

        if (pdfBytes.Length > MaxFileSizeBytes)
        {
            throw new AtsCheckerValidationException(
                "file_too_large", "O PDF excede o limite de 10 MB.");
        }

        // Magic bytes: extensão/content-type não provam nada.
        if (pdfBytes.Length < 5 ||
            pdfBytes[0] != (byte)'%' || pdfBytes[1] != (byte)'P' ||
            pdfBytes[2] != (byte)'D' || pdfBytes[3] != (byte)'F' ||
            pdfBytes[4] != (byte)'-')
        {
            throw new AtsCheckerValidationException(
                "not_a_pdf", "O arquivo enviado não é um PDF.");
        }

        ExtractedPdf extracted;
        try
        {
            extracted = Extract(pdfBytes);
        }
        catch (Exception ex) when (ex is not AtsCheckerValidationException)
        {
            throw new AtsCheckerValidationException(
                "invalid_pdf", "Não foi possível ler o PDF enviado.");
        }

        var checks = new List<AtsCheckerCheck>();
        var text = extracted.Text;
        var normalized = ProfileQaSelector.Normalize(text);
        var words = Tokenize(text);
        var wordCount = words.Count;

        checks.Add(Check("extractable_text",
            wordCount >= 100 ? "pass" : wordCount >= 20 ? "warn" : "fail",
            evidence: new()
            {
                ["words"] = wordCount,
                ["characters"] = text.Length,
                ["pagesWithText"] = extracted.PagesWithText,
                ["pages"] = extracted.PageCount
            }));

        var emails = EmailPattern.Matches(text).Count;
        checks.Add(Check("contact_email", emails > 0 ? "pass" : "fail",
            evidence: new() { ["emails"] = emails }));

        var phones = CountPhones(text);
        checks.Add(Check("contact_phone", phones > 0 ? "pass" : "warn",
            evidence: new() { ["phones"] = phones }));

        var links = LinkPattern.Matches(text).Count;
        var profileLinks = ProfileLinkPattern.Matches(normalized).Count;
        checks.Add(Check("contact_link",
            profileLinks > 0 ? "pass" : links > 0 ? "warn" : "warn",
            evidence: new() { ["links"] = links, ["profileLinks"] = profileLinks }));

        var sections = SectionHeadings
            .Where(s => s.Pattern.IsMatch(normalized))
            .Select(s => s.Code)
            .ToList();
        checks.Add(Check("section_headings",
            sections.Count >= 3 ? "pass" : sections.Count >= 1 ? "warn" : "fail",
            evidence: new() { ["sections"] = sections.Count },
            items: sections));

        checks.Add(Check("page_count",
            extracted.PageCount is >= 1 and <= 3 ? "pass"
                : extracted.PageCount == 4 ? "warn" : "fail",
            evidence: new() { ["pages"] = extracted.PageCount }));

        checks.Add(Check("word_count",
            wordCount is >= 400 and <= 1600 ? "pass"
                : wordCount is >= 200 and <= 2200 ? "warn" : "fail",
            evidence: new() { ["words"] = wordCount }));

        checks.Add(Check("file_size",
            pdfBytes.Length <= 2 * 1024 * 1024 ? "pass"
                : pdfBytes.Length <= 5 * 1024 * 1024 ? "warn" : "fail",
            evidence: new() { ["bytes"] = pdfBytes.Length }));

        var verbOccurrences = 0;
        var distinctVerbs = 0;
        foreach (var verb in ActionVerbs)
        {
            var count = CountWord(normalized, verb);
            if (count > 0)
            {
                distinctVerbs++;
                verbOccurrences += count;
            }
        }
        checks.Add(Check("action_verbs",
            distinctVerbs >= 8 ? "pass" : distinctVerbs >= 4 ? "warn" : "fail",
            evidence: new()
            {
                ["distinctVerbs"] = distinctVerbs,
                ["occurrences"] = verbOccurrences
            }));

        var quantifications = QuantificationPattern.Matches(text).Count;
        checks.Add(Check("quantification",
            quantifications >= 5 ? "pass" : quantifications >= 2 ? "warn" : "fail",
            evidence: new() { ["quantifiedResults"] = quantifications }));

        var clichesFound = Cliches
            .Where(c => normalized.Contains(ProfileQaSelector.Normalize(c)))
            .ToList();
        checks.Add(Check("cliches",
            clichesFound.Count == 0 ? "pass" : clichesFound.Count <= 2 ? "warn" : "fail",
            evidence: new() { ["cliches"] = clichesFound.Count },
            items: clichesFound.Take(MaxItems).ToList()));

        var repeated = words
            .Where(w => w.Length >= 4 && !Stopwords.Contains(w))
            .GroupBy(w => w)
            .Select(g => (Word: g.Key, Count: g.Count()))
            .OrderByDescending(x => x.Count)
            .ToList();
        var topCount = repeated.FirstOrDefault().Count;
        var repetitionLimit = Math.Max(10, wordCount * 2 / 100);
        checks.Add(Check("word_repetition",
            topCount <= repetitionLimit ? "pass"
                : topCount <= repetitionLimit * 2 ? "warn" : "fail",
            evidence: new()
            {
                ["topWordCount"] = topCount,
                ["limit"] = repetitionLimit
            },
            items: repeated.Take(5).Select(x => $"{x.Word} ({x.Count})").ToList()));

        var personal = PersonalDataPatterns
            .Select(p => (p.Code, Count: p.Pattern.Matches(normalized).Count))
            .Where(x => x.Count > 0)
            .ToList();
        var personalEvidence = new Dictionary<string, long>
        {
            ["categories"] = personal.Count
        };
        foreach (var (code, count) in personal)
        {
            personalEvidence[code] = count;
        }
        checks.Add(Check("personal_data",
            personal.Count == 0 ? "pass" : "warn",
            evidence: personalEvidence,
            items: personal.Select(x => x.Code).ToList()));

        checks.Add(DateConsistencyCheck(text, normalized));

        checks.Add(Check("layout_columns",
            extracted.PagesWithColumns == 0 ? "pass" : "warn",
            heuristic: true,
            evidence: new()
            {
                ["pagesWithColumns"] = extracted.PagesWithColumns,
                ["pages"] = extracted.PageCount
            }));

        checks.Add(Check("layout_tables",
            extracted.TableLikeRows < 4 ? "pass" : "warn",
            heuristic: true,
            evidence: new() { ["tableLikeRows"] = extracted.TableLikeRows }));

        checks.Add(Check("layout_icons_images",
            extracted.ImageCount == 0 && extracted.SymbolGlyphs == 0 ? "pass" : "warn",
            heuristic: true,
            evidence: new()
            {
                ["images"] = extracted.ImageCount,
                ["symbolGlyphs"] = extracted.SymbolGlyphs
            }));

        var nonStandardFonts = extracted.Fonts
            .Where(f => !IsStandardFont(f))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToList();
        checks.Add(Check("fonts",
            nonStandardFonts.Count == 0 ? "pass" : "warn",
            evidence: new()
            {
                ["distinctFonts"] = extracted.Fonts.Count,
                ["nonStandardFonts"] = nonStandardFonts.Count
            },
            items: nonStandardFonts.Take(MaxItems).ToList()));

        checks.Add(Check("headers_footers",
            extracted.RepeatedEdgeLines == 0 ? "pass" : "warn",
            heuristic: true,
            evidence: new()
            {
                ["repeatedEdgeLines"] = extracted.RepeatedEdgeLines,
                ["pages"] = extracted.PageCount
            }));

        AtsCheckerKeywordSummary? keywordSummary = null;
        if (keywords is not null)
        {
            var missing = keywords
                .Where(k => !AtsCoverageCalculator.HasInventoryEvidence(k, normalized))
                .ToList();
            var present = keywords.Count - missing.Count;
            keywordSummary = new AtsCheckerKeywordSummary(
                keywords.Count, present, missing.Take(MaxItems).ToList());
            var coverage = keywords.Count == 0 ? 100 : present * 100 / keywords.Count;
            checks.Add(Check("keywords",
                keywords.Count == 0 ? "warn"
                    : coverage >= 80 ? "pass" : coverage >= 50 ? "warn" : "fail",
                evidence: new()
                {
                    ["total"] = keywords.Count,
                    ["present"] = present,
                    ["missing"] = missing.Count,
                    ["coveragePercent"] = coverage
                },
                items: missing.Take(MaxItems).ToList()));
        }

        var score = checks.Count == 0
            ? 0
            : (int)Math.Round(checks.Average(c => c.Status switch
            {
                "pass" => 100.0,
                "warn" => 50.0,
                _ => 0.0
            }));

        return new AtsCheckerReport(
            score,
            extracted.PageCount,
            wordCount,
            pdfBytes.Length,
            jobId,
            keywordSummary,
            checks,
            DateTime.UtcNow);
    }

    /// <summary>
    /// Keywords da vaga para o check de cobertura: stack extraída (mesma
    /// fonte da cobertura ATS vigente); sem stack, requisitos obrigatórios
    /// curtos (frase longa não é keyword).
    /// </summary>
    internal static IReadOnlyList<string> ExtractRequirementKeywords(string? requirementsJson)
    {
        var stack = AtsCoverageCalculator.ExtractStackKeywords(requirementsJson);
        if (stack.Count > 0 || string.IsNullOrWhiteSpace(requirementsJson))
        {
            return stack;
        }

        var keywords = new List<string>();
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(requirementsJson);
            if (doc.RootElement.TryGetProperty("obrigatorios", out var required) &&
                required.ValueKind == System.Text.Json.JsonValueKind.Array)
            {
                foreach (var item in required.EnumerateArray())
                {
                    var term = item.GetString()?.Trim();
                    if (!string.IsNullOrWhiteSpace(term) &&
                        term.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length <= 4 &&
                        !keywords.Contains(term, StringComparer.OrdinalIgnoreCase))
                    {
                        keywords.Add(term);
                    }
                }
            }
        }
        catch (System.Text.Json.JsonException)
        {
            // Requisitos corrompidos: sem keywords (check avisa).
        }

        return keywords;
    }

    private sealed record ExtractedPdf(
        string Text,
        int PageCount,
        int PagesWithText,
        int PagesWithColumns,
        int TableLikeRows,
        int ImageCount,
        int SymbolGlyphs,
        int RepeatedEdgeLines,
        IReadOnlyList<string> Fonts);

    private static ExtractedPdf Extract(byte[] pdfBytes)
    {
        using var document = PdfDocument.Open(pdfBytes);
        if (document.NumberOfPages > MaxPages)
        {
            throw new AtsCheckerValidationException(
                "invalid_pdf", $"O PDF excede o limite de {MaxPages} páginas auditadas.");
        }

        var textParts = new List<string>();
        var fonts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pagesWithText = 0;
        var pagesWithColumns = 0;
        var tableLikeRows = 0;
        var imageCount = 0;
        var symbolGlyphs = 0;
        var edgeLines = new Dictionary<string, HashSet<int>>();

        var pageIndex = 0;
        foreach (var page in document.GetPages())
        {
            pageIndex++;
            var words = page.GetWords().ToList();
            // page.Text cola linhas sem separador em muitos PDFs
            // ("casadoNacionalidade"), quebrando fronteiras de palavra;
            // reconstruir por linhas de palavras é mais fiel ao layout.
            var pageText = words.Count > 0
                ? string.Join("\n", GroupLines(words)
                    .OrderByDescending(line => line.Max(w => w.BoundingBox.Top))
                    .Select(line => string.Join(" ",
                        line.OrderBy(w => w.BoundingBox.Left).Select(w => w.Text))))
                : page.Text ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(pageText))
            {
                pagesWithText++;
                textParts.Add(pageText);
            }

            if (LooksLikeColumns(words, page.Width))
            {
                pagesWithColumns++;
            }
            tableLikeRows += CountTableLikeRows(words);

            foreach (var letter in page.Letters)
            {
                var font = NormalizeFontName(letter.FontName);
                if (!string.IsNullOrWhiteSpace(font))
                {
                    fonts.Add(font);
                    if (IsSymbolFont(font))
                    {
                        symbolGlyphs++;
                    }
                }
            }

            try
            {
                imageCount += page.GetImages().Count();
            }
            catch
            {
                // Imagem ilegível não invalida a auditoria do texto.
            }

            foreach (var line in EdgeLines(words, page.Height))
            {
                if (!edgeLines.TryGetValue(line, out var pages))
                {
                    pages = [];
                    edgeLines[line] = pages;
                }
                pages.Add(pageIndex);
            }
        }

        var repeatedEdgeLines = edgeLines.Values.Count(pages => pages.Count >= 2);

        return new ExtractedPdf(
            string.Join("\n", textParts),
            document.NumberOfPages,
            pagesWithText,
            pagesWithColumns,
            tableLikeRows,
            imageCount,
            symbolGlyphs,
            repeatedEdgeLines,
            fonts.ToList());
    }

    /// <summary>
    /// Heurística de duas colunas: massa de palavras dos dois lados da
    /// página com sobreposição vertical — layout em coluna única quase
    /// nunca tem 25%+ das palavras começando depois de 55% da largura
    /// ao mesmo tempo em que 25%+ terminam antes de 45%.
    /// </summary>
    private static bool LooksLikeColumns(
        IReadOnlyList<UglyToad.PdfPig.Content.Word> words, double pageWidth)
    {
        if (words.Count < 40 || pageWidth <= 0) return false;
        var left = words.Count(w => w.BoundingBox.Right < pageWidth * 0.45);
        var right = words.Count(w => w.BoundingBox.Left > pageWidth * 0.55);
        return left >= words.Count * 0.25 && right >= words.Count * 0.25;
    }

    /// <summary>
    /// Heurística de tabela: linhas (mesma faixa vertical) com 3+
    /// segmentos separados por vãos largos, repetidas na página.
    /// </summary>
    private static int CountTableLikeRows(
        IReadOnlyList<UglyToad.PdfPig.Content.Word> words)
    {
        var rows = 0;
        foreach (var line in GroupLines(words))
        {
            var ordered = line.OrderBy(w => w.BoundingBox.Left).ToList();
            var segments = 1;
            for (var i = 1; i < ordered.Count; i++)
            {
                if (ordered[i].BoundingBox.Left - ordered[i - 1].BoundingBox.Right > 36)
                {
                    segments++;
                }
            }
            if (segments >= 3)
            {
                rows++;
            }
        }
        return rows;
    }

    /// <summary>Linhas do topo/rodapé (8% da altura), sem número de página.</summary>
    private static IEnumerable<string> EdgeLines(
        IReadOnlyList<UglyToad.PdfPig.Content.Word> words, double pageHeight)
    {
        if (pageHeight <= 0) yield break;
        foreach (var line in GroupLines(words))
        {
            var top = line.Max(w => w.BoundingBox.Top);
            var bottom = line.Min(w => w.BoundingBox.Bottom);
            var isHeader = top > pageHeight * 0.92;
            var isFooter = bottom < pageHeight * 0.08;
            if (!isHeader && !isFooter) continue;

            var text = string.Join(" ",
                line.OrderBy(w => w.BoundingBox.Left).Select(w => w.Text));
            var normalized = ProfileQaSelector.Normalize(text);
            normalized = Regex.Replace(normalized, @"\d+", "#").Trim();
            if (normalized.Length >= 3)
            {
                yield return (isHeader ? "h:" : "f:") + normalized;
            }
        }
    }

    private static IEnumerable<List<UglyToad.PdfPig.Content.Word>> GroupLines(
        IReadOnlyList<UglyToad.PdfPig.Content.Word> words)
    {
        var lines = new List<List<UglyToad.PdfPig.Content.Word>>();
        foreach (var word in words.OrderByDescending(w => w.BoundingBox.Top))
        {
            var line = lines.FirstOrDefault(l =>
                Math.Abs(l[0].BoundingBox.Bottom - word.BoundingBox.Bottom) <= 2);
            if (line is null)
            {
                line = [];
                lines.Add(line);
            }
            line.Add(word);
        }
        return lines;
    }

    private static AtsCheckerCheck DateConsistencyCheck(string text, string normalized)
    {
        var ranges = 0;
        var inverted = 0;
        var future = 0;
        var formats = new HashSet<string>();
        var currentYear = DateTime.UtcNow.Year;

        foreach (Match match in MonthYearRangePattern.Matches(normalized))
        {
            ranges++;
            formats.Add("month_year");
            var startYear = int.Parse(match.Groups[2].Value);
            var endText = match.Groups[4].Value;
            if (endText is "atual" or "presente" or "present" or "current" or "hoje")
            {
                continue;
            }
            var endYear = int.Parse(endText);
            var startMonth = MonthNumber(match.Groups[1].Value);
            var endMonth = MonthNumber(match.Groups[3].Value);
            if (endYear < startYear ||
                (endYear == startYear && endMonth > 0 && startMonth > 0 && endMonth < startMonth))
            {
                inverted++;
            }
            if (endYear > currentYear + 1) future++;
        }

        foreach (Match match in YearRangePattern.Matches(text))
        {
            ranges++;
            formats.Add("year");
            var startYear = int.Parse(match.Groups[1].Value);
            var endText = match.Groups[2].Value;
            if (endText is "atual" or "presente" or "present" or "current" or "hoje" ||
                endText.Length != 4)
            {
                continue;
            }
            var endYear = int.Parse(endText);
            if (endYear < startYear) inverted++;
            if (endYear > currentYear + 1) future++;
        }

        if (NumericDatePattern.IsMatch(text)) formats.Add("numeric");
        if (MonthNameYearPattern.IsMatch(normalized)) formats.Add("month_name");

        var status = inverted > 0 ? "fail"
            : ranges == 0 || future > 0 || formats.Count >= 3 ? "warn"
            : "pass";
        return Check("date_consistency", status,
            evidence: new()
            {
                ["ranges"] = ranges,
                ["invertedRanges"] = inverted,
                ["futureRanges"] = future,
                ["formats"] = formats.Count
            });
    }

    private static int MonthNumber(string month) => month switch
    {
        "jan" or "janeiro" or "january" => 1,
        "fev" or "fevereiro" or "feb" or "february" => 2,
        "mar" or "marco" or "march" => 3,
        "abr" or "abril" or "apr" or "april" => 4,
        "mai" or "maio" or "may" => 5,
        "jun" or "junho" or "june" => 6,
        "jul" or "julho" or "july" => 7,
        "ago" or "agosto" or "aug" or "august" => 8,
        "set" or "setembro" or "sep" or "sept" or "september" => 9,
        "out" or "outubro" or "oct" or "october" => 10,
        "nov" or "novembro" or "november" => 11,
        "dez" or "dezembro" or "dec" or "december" => 12,
        _ => int.TryParse(month, out var numeric) ? numeric : 0
    };

    private static AtsCheckerCheck Check(
        string code,
        string status,
        bool heuristic = false,
        Dictionary<string, long>? evidence = null,
        IReadOnlyList<string>? items = null) =>
        new(code, status, heuristic,
            evidence ?? new Dictionary<string, long>(),
            items ?? []);

    private static List<string> Tokenize(string text) =>
        ProfileQaSelector.Normalize(text)
            .Split([' ', '\n', '\r', '\t', ',', '.', ';', ':', '(', ')', '[', ']',
                    '{', '}', '/', '\\', '|', '-', '_', '"', '\'', '=', '>', '<',
                    '·', '•', '+', '*'],
                StringSplitOptions.RemoveEmptyEntries)
            .Where(t => t.Any(char.IsLetter))
            .ToList();

    private static int CountWord(string normalizedText, string normalizedWord) =>
        Regex.Matches(normalizedText, $@"\b{Regex.Escape(normalizedWord)}\b").Count;

    private static int CountPhones(string text)
    {
        var count = 0;
        foreach (Match match in PhonePattern.Matches(text))
        {
            var digits = match.Value.Count(char.IsDigit);
            if (digits is >= 10 and <= 13)
            {
                count++;
            }
        }
        return count;
    }

    private static string NormalizeFontName(string? fontName)
    {
        if (string.IsNullOrWhiteSpace(fontName)) return string.Empty;
        var name = fontName.Trim();
        // Prefixo de subset de fonte embutida: "ABCDEF+Calibri".
        var plus = name.IndexOf('+');
        if (plus is >= 0 and <= 7)
        {
            name = name[(plus + 1)..];
        }
        return name;
    }

    private static bool IsStandardFont(string font)
    {
        var normalized = ProfileQaSelector.Normalize(font)
            .Replace("-", " ").Replace(",", " ");
        return StandardFonts.Any(standard =>
            normalized.StartsWith(standard, StringComparison.Ordinal));
    }

    private static bool IsSymbolFont(string font)
    {
        var normalized = ProfileQaSelector.Normalize(font);
        return normalized.Contains("wingdings") ||
               normalized.Contains("symbol") ||
               normalized.Contains("fontawesome") ||
               normalized.Contains("materialicons") ||
               normalized.Contains("icomoon") ||
               normalized.Contains("zapfdingbats");
    }

    private static readonly Regex EmailPattern = new(
        @"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}", RegexOptions.Compiled);

    // Telefone BR/internacional com separadores; a contagem de dígitos
    // filtra datas e intervalos de anos.
    private static readonly Regex PhonePattern = new(
        @"(?:\+\d{1,3}[\s.-]?)?(?:\(\d{2,3}\)[\s.-]?|\d{2,3}[\s.-])\d{4,5}[\s.-]\d{4}\b",
        RegexOptions.Compiled);

    private static readonly Regex LinkPattern = new(
        @"(?:https?://|www\.)[^\s]+", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex ProfileLinkPattern = new(
        @"\b(?:linkedin\.com|github\.com)\b", RegexOptions.Compiled);

    private static readonly Regex QuantificationPattern = new(
        @"\d+(?:[.,]\d+)?\s*(?:%|por cento|percent)|\b(?:r\$|us\$|\$|€)\s*\d|\d+\s*(?:mil|milhoes|milhões|million|k\b|x\b|anos|years|usuarios|usuários|users|clientes|customers|projetos|projects)|\b(?!(?:19|20)\d{2}\b)\d{2,}\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex MonthYearRangePattern = new(
        @"\b(jan|fev|mar|abr|mai|jun|jul|ago|set|out|nov|dez|feb|apr|may|aug|sep|sept|oct|dec|\d{1,2})[/\s.-]+(\d{4})\s*(?:-|–|—|a|to|ate|até)\s*(jan|fev|mar|abr|mai|jun|jul|ago|set|out|nov|dez|feb|apr|may|aug|sep|sept|oct|dec|\d{1,2})?[/\s.-]*(\d{4}|atual|presente|present|current|hoje)\b",
        RegexOptions.Compiled);

    private static readonly Regex YearRangePattern = new(
        @"\b((?:19|20)\d{2})\s*(?:-|–|—)\s*((?:19|20)\d{2}|atual|presente|present|current|hoje)\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex NumericDatePattern = new(
        @"\b\d{1,2}/\d{1,2}/\d{2,4}\b", RegexOptions.Compiled);

    private static readonly Regex MonthNameYearPattern = new(
        @"\b(janeiro|fevereiro|marco|abril|maio|junho|julho|agosto|setembro|outubro|novembro|dezembro|january|february|march|april|june|july|august|september|october|november|december)\s+(?:de\s+)?\d{4}\b",
        RegexOptions.Compiled);

    private static readonly (string Code, Regex Pattern)[] SectionHeadings =
    [
        ("experience", new Regex(@"\b(experiencia profissional|experiencia|professional experience|work experience|employment history|historico profissional)\b", RegexOptions.Compiled)),
        ("education", new Regex(@"\b(formacao academica|formacao|educacao|education|academic background)\b", RegexOptions.Compiled)),
        ("skills", new Regex(@"\b(habilidades|competencias|skills|technical skills|stack|tecnologias)\b", RegexOptions.Compiled)),
        ("summary", new Regex(@"\b(resumo|sumario|perfil profissional|summary|profile|objective|objetivo)\b", RegexOptions.Compiled)),
        ("languages", new Regex(@"\b(idiomas|languages)\b", RegexOptions.Compiled)),
        ("certifications", new Regex(@"\b(certificacoes|certifications|certificados)\b", RegexOptions.Compiled))
    ];

    private static readonly (string Code, Regex Pattern)[] PersonalDataPatterns =
    [
        ("marital_status", new Regex(@"\b(estado civil|solteiro|solteira|casado|casada|divorciado|divorciada|viuvo|viuva|marital status|single|married|divorced|widowed)\b", RegexOptions.Compiled)),
        ("nationality", new Regex(@"\b(nacionalidade|nationality|brasileiro|brasileira|brazilian)\b", RegexOptions.Compiled)),
        ("date_of_birth", new Regex(@"\b(data de nascimento|nascimento|date of birth|born on|idade\s*[:\-]?\s*\d{2}\s*anos)\b", RegexOptions.Compiled)),
        ("government_id", new Regex(@"\b(cpf|rg|cnpj)\b\s*[:\-]?\s*\d", RegexOptions.Compiled))
    ];

    private static readonly string[] StandardFonts =
    [
        "arial", "helvetica", "times", "calibri", "cambria", "garamond",
        "georgia", "verdana", "tahoma", "segoe ui", "liberation", "dejavu",
        "carlito", "caladea", "aptos", "noto sans", "noto serif", "roboto",
        "open sans", "lato", "source sans", "inter", "courier new"
    ];

    private static readonly HashSet<string> Stopwords =
    [
        "para", "com", "uma", "dos", "das", "que", "por", "pelo", "pela",
        "seu", "sua", "mais", "como", "anos", "sobre", "entre", "tambem",
        "the", "and", "with", "for", "from", "that", "this", "years",
        "using", "used", "work", "team", "including"
    ];

    // Verbos de ação PT (formas comuns de currículo) + EN.
    private static readonly string[] ActionVerbs =
    [
        "desenvolvi", "desenvolveu", "implementei", "implementou", "criei",
        "criou", "liderei", "liderou", "reduzi", "reduziu", "aumentei",
        "aumentou", "otimizei", "otimizou", "automatizei", "automatizou",
        "projetei", "projetou", "entreguei", "entregou", "migrei", "migrou",
        "integrei", "integrou", "construi", "construiu", "melhorei",
        "melhorou", "gerenciei", "gerenciou", "coordenei", "coordenou",
        "desenhei", "desenhou", "implantei", "implantou", "modernizei",
        "modernizou", "developed", "implemented", "created", "led",
        "reduced", "increased", "optimized", "automated", "designed",
        "delivered", "migrated", "integrated", "built", "improved",
        "managed", "architected", "launched", "shipped", "refactored",
        "mentored", "owned", "drove", "achieved", "saved"
    ];

    private static readonly string[] Cliches =
    [
        "proativo", "proativa", "dinamico", "dinamica", "perfeccionista",
        "pensar fora da caixa", "fora da caixa", "espirito de equipe",
        "trabalho em equipe", "facilidade de aprendizado", "aprendizado rapido",
        "orientado a resultados", "focado em resultados", "multitarefa",
        "sinergia", "hands-on", "team player", "hard worker", "go-getter",
        "think outside the box", "outside the box", "results-driven",
        "detail-oriented", "self-starter", "fast learner", "synergy",
        "dynamic professional", "passionate about", "apaixonado por tecnologia"
    ];
}
