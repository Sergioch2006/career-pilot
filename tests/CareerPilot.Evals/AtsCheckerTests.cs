using System.Text;
using CareerPilot.Api.Services;
using Xunit;

namespace CareerPilot.Evals;

/// <summary>
/// Auditoria determinística de PDF externo (spec 001): PDF sintético
/// mínimo gerado no próprio teste — sem fixture binária, sem IA, sem
/// dado real. Heurísticas de layout são validadas como heurísticas.
/// </summary>
public class AtsCheckerTests
{
    private static readonly string[] Fillers =
    [
        "plataforma", "servicos", "integracao", "arquitetura", "entrega",
        "qualidade", "automacao", "observabilidade", "seguranca", "dados",
        "produto", "clientes", "operacao", "performance", "escalabilidade",
        "modernizacao", "migracao", "governanca", "processos", "sistemas"
    ];

    private static List<(string Text, double X, double Y)> Lines(
        IEnumerable<string> texts, double x = 40, double startY = 740)
    {
        var lines = new List<(string, double, double)>();
        var y = startY;
        foreach (var text in texts)
        {
            lines.Add((text, x, y));
            y -= 16;
        }
        return lines;
    }

    private static byte[] GoodResumePdf()
    {
        var header = new[]
        {
            "Alex Example - Senior Full Stack Software Engineer",
            "alex@example.com | +55 49 99999-1234 | linkedin.com/in/alexexample",
            "Resumo profissional",
            "Engenheiro senior com experiencia em C# e React, ingles avancado.",
            "Habilidades",
            "C# .NET ASP.NET Core React TypeScript SQL Server Azure Docker",
            "Experiencia profissional"
        };
        var verbs = new[]
        {
            "Desenvolvi", "Implementei", "Criei", "Reduzi", "Aumentei",
            "Otimizei", "Automatizei", "Projetei", "Entreguei", "Migrei",
            "Integrei", "Melhorei"
        };
        var bullets = verbs.Select((verb, i) =>
            $"{verb} {Fillers[i % Fillers.Length]} e {Fillers[(i + 7) % Fillers.Length]} " +
            $"com ganho de {10 + i}% para {20 + i} mil usuarios em producao continua.");
        var page1 = Lines(header.Concat(bullets)
            .Concat(["Empresa Beta - Desenvolvedor Senior - 01/2020 - 12/2025"]));

        var page2Texts = new List<string>
        {
            "Empresa Gama - Desenvolvedor - 01/2015 - 12/2019",
            "Formacao academica",
            "Bacharelado em Ciencia da Computacao - 2008 - 2013",
            "Idiomas",
            "Portugues nativo e ingles avancado com comunicacao diaria."
        };
        for (var i = 0; i < 22; i++)
        {
            page2Texts.Add(
                $"Atuei com {Fillers[i % Fillers.Length]}, {Fillers[(i + 3) % Fillers.Length]} " +
                $"e {Fillers[(i + 11) % Fillers.Length]} em times distribuidos de produto digital.");
        }

        return SyntheticPdf.Build([page1, Lines(page2Texts)]);
    }

    private static CareerPilot.Api.DTOs.AtsCheckerCheck Check(
        CareerPilot.Api.DTOs.AtsCheckerReport report, string code) =>
        report.Checks.Single(c => c.Code == code);

    [Fact]
    public void Audit_GoodResume_ShouldPassCoreChecks()
    {
        var report = AtsPdfAuditor.Audit(GoodResumePdf());

        Assert.Equal(2, report.PageCount);
        Assert.True(report.WordCount >= 300, $"words={report.WordCount}");
        Assert.Null(report.Keywords);
        Assert.Equal("pass", Check(report, "extractable_text").Status);
        Assert.Equal("pass", Check(report, "contact_email").Status);
        Assert.Equal("pass", Check(report, "contact_phone").Status);
        Assert.Equal("pass", Check(report, "contact_link").Status);
        Assert.Equal("pass", Check(report, "section_headings").Status);
        Assert.Equal("pass", Check(report, "page_count").Status);
        Assert.Equal("pass", Check(report, "action_verbs").Status);
        Assert.Equal("pass", Check(report, "quantification").Status);
        Assert.Equal("pass", Check(report, "personal_data").Status);
        Assert.DoesNotContain(report.Checks, c => c.Code == "keywords");
        Assert.True(report.Score >= 70, $"score={report.Score}");
    }

    [Fact]
    public void Audit_WithJobKeywords_ShouldReportMissing()
    {
        var report = AtsPdfAuditor.Audit(
            GoodResumePdf(), ["C#", "React", "Kafka", "AKS"], jobId: 7);

        Assert.NotNull(report.Keywords);
        Assert.Equal(4, report.Keywords!.Total);
        Assert.Equal(2, report.Keywords.Present);
        Assert.Contains("Kafka", report.Keywords.Missing);
        Assert.Contains("AKS", report.Keywords.Missing);
        Assert.Equal("warn", Check(report, "keywords").Status);
        Assert.Equal(7, report.JobId);
    }

    [Fact]
    public void Audit_PdfWithoutText_ShouldFailExtractableText()
    {
        var pdf = SyntheticPdf.Build([[]]);

        var report = AtsPdfAuditor.Audit(pdf);

        Assert.Equal(0, report.WordCount);
        Assert.Equal("fail", Check(report, "extractable_text").Status);
        Assert.Equal("fail", Check(report, "contact_email").Status);
    }

    [Fact]
    public void Audit_PersonalDataAndCliches_ShouldWarnWithCategoriesOnly()
    {
        var lines = Lines(
        [
            "Alex Example",
            "Estado civil: casado",
            "Nacionalidade: brasileiro",
            "Data de nascimento: 01/01/1990",
            "Profissional proativo, dinamico, team player e perfeccionista."
        ]);

        var report = AtsPdfAuditor.Audit(SyntheticPdf.Build([lines]));

        var personal = Check(report, "personal_data");
        Assert.Equal("warn", personal.Status);
        Assert.Contains("marital_status", personal.Items);
        Assert.Contains("nationality", personal.Items);
        Assert.Contains("date_of_birth", personal.Items);
        // Valor do dado pessoal nunca volta no relatório.
        Assert.DoesNotContain(personal.Items, item => item.Contains("1990"));
        Assert.Equal("fail", Check(report, "cliches").Status);
    }

    [Fact]
    public void Audit_InvertedDateRange_ShouldFailDateConsistency()
    {
        var lines = Lines(
        [
            "Alex Example alex@example.com",
            "Experiencia profissional",
            "Empresa Beta - Desenvolvedor - 2025 - 2020"
        ]);

        var report = AtsPdfAuditor.Audit(SyntheticPdf.Build([lines]));

        var dates = Check(report, "date_consistency");
        Assert.Equal("fail", dates.Status);
        Assert.Equal(1, dates.Evidence["invertedRanges"]);
    }

    [Fact]
    public void Audit_TwoColumnLayout_ShouldWarnHeuristic()
    {
        var left = Lines(
            Enumerable.Range(0, 30).Select(i => $"coluna esquerda item{i} texto"),
            x: 40);
        var right = Lines(
            Enumerable.Range(0, 30).Select(i => $"coluna direita item{i} texto"),
            x: 360);

        var report = AtsPdfAuditor.Audit(SyntheticPdf.Build([left.Concat(right).ToList()]));

        var columns = Check(report, "layout_columns");
        Assert.True(columns.Heuristic);
        Assert.Equal("warn", columns.Status);
        Assert.Equal(1, columns.Evidence["pagesWithColumns"]);
    }

    [Fact]
    public void Audit_RepeatedHeader_ShouldWarnHeadersFooters()
    {
        List<(string, double, double)> Page(string body) =>
        [
            ("Alex Example - alex@example.com", 40, 770),
            (body, 40, 700)
        ];

        var report = AtsPdfAuditor.Audit(SyntheticPdf.Build(
            [Page("Experiencia profissional pagina um"), Page("Formacao pagina dois")]));

        var headers = Check(report, "headers_footers");
        Assert.True(headers.Heuristic);
        Assert.Equal("warn", headers.Status);
        Assert.True(headers.Evidence["repeatedEdgeLines"] >= 1);
    }

    [Fact]
    public void Audit_NonStandardFont_ShouldWarnFonts()
    {
        var pdf = SyntheticPdf.Build(
            [Lines(["Alex Example alex@example.com"])], fontName: "Courier");

        var report = AtsPdfAuditor.Audit(pdf);

        var fonts = Check(report, "fonts");
        Assert.Equal("warn", fonts.Status);
        Assert.Contains(fonts.Items,
            item => item.Contains("Courier", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Audit_RepeatedWord_ShouldWarnOrFailRepetition()
    {
        var lines = Lines(
            Enumerable.Range(0, 40).Select(_ => "kubernetes kubernetes kubernetes"));

        var report = AtsPdfAuditor.Audit(SyntheticPdf.Build([lines]));

        var repetition = Check(report, "word_repetition");
        Assert.NotEqual("pass", repetition.Status);
        Assert.Contains(repetition.Items, item => item.StartsWith("kubernetes"));
    }

    [Theory]
    [InlineData("not_a_pdf")]
    public void Audit_NonPdfBytes_ShouldThrowValidation(string expectedCode)
    {
        var ex = Assert.Throws<AtsCheckerValidationException>(
            () => AtsPdfAuditor.Audit(Encoding.UTF8.GetBytes("isto nao e um pdf")));
        Assert.Equal(expectedCode, ex.Code);
    }

    [Fact]
    public void Audit_CorruptedPdf_ShouldThrowInvalidPdf()
    {
        var bytes = Encoding.UTF8.GetBytes("%PDF-1.4 lixo sem objetos validos");
        var ex = Assert.Throws<AtsCheckerValidationException>(
            () => AtsPdfAuditor.Audit(bytes));
        Assert.Equal("invalid_pdf", ex.Code);
    }

    [Fact]
    public void Audit_OversizedFile_ShouldThrowFileTooLarge()
    {
        var bytes = new byte[AtsPdfAuditor.MaxFileSizeBytes + 1];
        Encoding.UTF8.GetBytes("%PDF-").CopyTo(bytes, 0);
        var ex = Assert.Throws<AtsCheckerValidationException>(
            () => AtsPdfAuditor.Audit(bytes));
        Assert.Equal("file_too_large", ex.Code);
    }

    [Fact]
    public async Task AuditAsync_UnknownJob_ShouldThrowKeyNotFound()
    {
        await using var testDb = await TestDb.CreateAsync();
        var service = new AtsCheckerService(testDb.Db);

        await Assert.ThrowsAsync<KeyNotFoundException>(
            () => service.AuditAsync(GoodResumePdf(), jobId: 999));
    }
}

/// <summary>PDF mínimo válido (Helvetica/Type1) para os testes.</summary>
internal static class SyntheticPdf
{
    public static byte[] Build(
        IReadOnlyList<List<(string Text, double X, double Y)>> pages,
        string fontName = "Helvetica")
    {
        var objects = new List<byte[]>();
        // 1: catálogo, 2: páginas, 3: fonte; depois página+conteúdo.
        var pageObjectNumbers = pages
            .Select((_, i) => 4 + i * 2)
            .ToList();
        objects.Add(Ascii("<< /Type /Catalog /Pages 2 0 R >>"));
        objects.Add(Ascii(
            $"<< /Type /Pages /Kids [{string.Join(" ", pageObjectNumbers.Select(n => $"{n} 0 R"))}] /Count {pages.Count} >>"));
        objects.Add(Ascii(
            $"<< /Type /Font /Subtype /Type1 /BaseFont /{fontName} /Encoding /WinAnsiEncoding >>"));

        for (var i = 0; i < pages.Count; i++)
        {
            var contentNumber = 5 + i * 2;
            objects.Add(Ascii(
                $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] " +
                $"/Resources << /Font << /F1 3 0 R >> >> /Contents {contentNumber} 0 R >>"));

            var content = new StringBuilder();
            foreach (var (text, x, y) in pages[i])
            {
                content.Append("BT /F1 11 Tf ")
                    .Append(x.ToString("0", System.Globalization.CultureInfo.InvariantCulture))
                    .Append(' ')
                    .Append(y.ToString("0", System.Globalization.CultureInfo.InvariantCulture))
                    .Append(" Td (")
                    .Append(Escape(text))
                    .Append(") Tj ET\n");
            }
            var stream = Ascii(content.ToString());
            using var ms = new MemoryStream();
            ms.Write(Ascii($"<< /Length {stream.Length} >>\nstream\n"));
            ms.Write(stream);
            ms.Write(Ascii("\nendstream"));
            objects.Add(ms.ToArray());
        }

        using var output = new MemoryStream();
        output.Write(Ascii("%PDF-1.4\n"));
        var offsets = new List<long>();
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(output.Position);
            output.Write(Ascii($"{i + 1} 0 obj\n"));
            output.Write(objects[i]);
            output.Write(Ascii("\nendobj\n"));
        }

        var xrefPosition = output.Position;
        var xref = new StringBuilder();
        xref.Append($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets)
        {
            xref.Append($"{offset:0000000000} 00000 n \n");
        }
        xref.Append(
            $"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\n" +
            $"startxref\n{xrefPosition}\n%%EOF");
        output.Write(Ascii(xref.ToString()));
        return output.ToArray();
    }

    private static byte[] Ascii(string text) => Encoding.ASCII.GetBytes(text);

    private static string Escape(string text) =>
        text.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)");
}
