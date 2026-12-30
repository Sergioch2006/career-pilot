using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace CareerPilot.Api.Services;

/// <summary>
/// Idioma do currículo ATS decidido deterministicamente (sem LLM), regra
/// do usuário de 2026-12-29: vaga em inglês OU vaga que exige inglês
/// fluente OU avançado gera currículo em inglês; nos demais casos, em
/// português. Antes quem decidia era o modelo, e uma vaga em português
/// com "Inglês Fluente" no título gerou ATS em português.
///
/// Correção do usuário em 2026-12-29 15:08: ele tem inglês avançado
/// (6+ anos em multinacionais, comunicação diária em inglês), então
/// "inglês avançado / advanced English" também dispara ATS em inglês
/// (antes só fluência disparava). Inglês básico/intermediário sozinho
/// não muda o idioma. Quando a vaga exige só avançado, o ATS afirma
/// "Advanced English" e nunca fluência (ver AtsLanguageEnforcer).
/// </summary>
public static class AtsLanguageDetector
{
    public const string English = "en";
    public const string Portuguese = "pt";

    // "inglês fluente", "fluência em inglês", "fluent English",
    // "English fluency", "fluency in English", "fluent in English"...
    // A janela curta sem vírgula/ponto evita falso positivo do tipo
    // "inglês intermediário, espanhol fluente".
    private static readonly Regex FluentEnglishPattern = new(
        @"\b(ingles|english)\b[^.,;\n]{0,25}?\b(fluente|fluent|fluencia|fluency)\b" +
        @"|\b(fluente|fluent|fluencia|fluency)\b[^.,;\n]{0,25}?\b(ingles|english)\b",
        RegexOptions.Compiled);

    // "inglês avançado", "inglês em nível avançado", "advanced English",
    // "advanced proficiency in English", "nível avançado de inglês",
    // "English at an advanced level". Conectores restritos para não
    // disparar em "English and advanced Spanish" nem em
    // "inglês intermediário, espanhol avançado".
    private static readonly Regex AdvancedEnglishPattern = new(
        @"\b(ingles|english)\b(?:\s+(?:em|de|com|at|an|a|with|nivel|level|proficiency|fluencia|fluency)){0,3}\s+(?:avancado|avancada|advanced)\b" +
        @"|\b(?:avancado|avancada|advanced)\b\s+(?:(?:proficiency|level|nivel|knowledge|conhecimento)\s+)?(?:(?:in|of|de|em)\s+)?(?:ingles|english)\b",
        RegexOptions.Compiled);

    private static readonly HashSet<string> PortugueseStopwords =
    [
        "de", "que", "do", "da", "dos", "das", "em", "para", "com", "uma",
        "os", "ao", "aos", "na", "nas", "nos", "por", "pelo", "pela", "seu",
        "sua", "voce", "experiencia", "conhecimento", "desenvolvimento",
        "requisitos", "vaga", "atuacao", "equipe", "anos", "remoto",
        "remota", "empresa", "profissional", "habilidades", "formacao",
        "pleno", "cargo", "contratacao", "beneficios", "diferenciais",
        "obrigatorios", "desejaveis", "gestao", "sistemas", "aplicacoes",
        "responsabilidades", "atribuicoes", "buscamos", "procuramos"
    ];

    private static readonly HashSet<string> EnglishStopwords =
    [
        "the", "and", "with", "for", "you", "your", "our", "will", "are",
        "experience", "requirements", "knowledge", "development", "team",
        "role", "work", "years", "remote", "responsibilities", "skills",
        "ability", "strong", "including", "within", "across", "building",
        "engineer", "engineering", "looking", "join", "opportunity",
        "position", "candidate", "qualifications", "preferred", "about",
        "who", "what", "have", "has", "from", "this", "that", "into",
        "using", "required", "requiring"
    ];

    /// <summary>
    /// A vaga exige inglês fluente? Procura no título, na descrição e
    /// nos requisitos extraídos (a extração pode trazer o termo mesmo
    /// quando a descrição veio truncada do alerta).
    /// </summary>
    public static bool RequiresFluentEnglish(params string?[] texts) =>
        texts.Any(text => !string.IsNullOrWhiteSpace(text) &&
            FluentEnglishPattern.IsMatch(ProfileQaSelector.Normalize(text)));

    /// <summary>A vaga exige inglês avançado (sem necessariamente fluência)?</summary>
    public static bool RequiresAdvancedEnglish(params string?[] texts) =>
        texts.Any(text => !string.IsNullOrWhiteSpace(text) &&
            AdvancedEnglishPattern.IsMatch(ProfileQaSelector.Normalize(text)));

    /// <summary>
    /// A vaga exige inglês em nível que gera ATS em inglês: fluente
    /// ou avançado (regra do usuário, correção de 2026-12-29 15:08).
    /// </summary>
    public static bool RequiresEnglishProficiency(params string?[] texts) =>
        RequiresFluentEnglish(texts) || RequiresAdvancedEnglish(texts);

    public static string Detect(string? title, string? description, string? requirementsJson = null)
    {
        if (RequiresEnglishProficiency(title, description, requirementsJson))
        {
            return English;
        }

        var (portuguese, english) = Score($"{title} {description}");
        // Descrição em inglês: stopwords EN dominam com folga. Texto
        // curto/misto sem exigência de inglês avançado/fluente fica em português.
        return english >= 3 && english > portuguese * 1.5
            ? English
            : Portuguese;
    }

    internal static (int Portuguese, int English) Score(string? text)
    {
        var portuguese = 0;
        var english = 0;
        if (string.IsNullOrWhiteSpace(text)) return (0, 0);

        foreach (var token in ProfileQaSelector.Normalize(text)
                     .Split([' ', '\n', '\r', '\t', ',', '.', ';', ':', '(', ')',
                             '[', ']', '{', '}', '/', '\\', '|', '-', '_', '"',
                             '\'', '=', '>', '<', '·', '•'],
                         StringSplitOptions.RemoveEmptyEntries))
        {
            if (PortugueseStopwords.Contains(token)) portuguese++;
            else if (EnglishStopwords.Contains(token)) english++;
        }

        return (portuguese, english);
    }
}

/// <summary>
/// Frases em linguagem natural com forma conhecida nos dois idiomas.
/// Termo técnico (C#, Azure Service Bus) é neutro e mantém a grafia
/// exata da vaga; frase natural segue o idioma do currículo: a
/// cobertura conta "Fluent English" como presença de "Inglês fluente"
/// (e "Advanced English" como presença de "Inglês avançado")
/// (e vice-versa) e a injeção determinística injeta a forma do idioma
/// do currículo, nunca a frase no outro idioma.
/// </summary>
public static class AtsTermEquivalents
{
    private static readonly (string Portuguese, string English)[] Pairs =
    [
        ("Inglês fluente", "Fluent English"),
        ("Fluência em inglês", "English fluency"),
        ("Inglês avançado", "Advanced English"),
        ("Nível avançado de inglês", "Advanced English level"),
        ("Microsserviços", "Microservices"),
        ("Controle de versionamento", "Version control"),
        ("Modelagem de dados", "Data modeling"),
        ("Consultas SQL", "SQL queries"),
        ("Segurança da informação", "Information security"),
        ("Testes automatizados", "Automated tests")
    ];

    /// <summary>Todas as formas conhecidas do termo, incluindo ele mesmo.</summary>
    public static IReadOnlyList<string> Forms(string keyword)
    {
        var normalized = ProfileQaSelector.Normalize(keyword);
        foreach (var (portuguese, english) in Pairs)
        {
            if (normalized == ProfileQaSelector.Normalize(portuguese) ||
                normalized == ProfileQaSelector.Normalize(english))
            {
                return [portuguese, english];
            }
        }

        return [keyword];
    }

    /// <summary>Forma do termo no idioma do currículo (ele mesmo, se neutro).</summary>
    public static string LocalizedForm(string keyword, string? language)
    {
        var normalized = ProfileQaSelector.Normalize(keyword);
        foreach (var (portuguese, english) in Pairs)
        {
            if (normalized == ProfileQaSelector.Normalize(portuguese) ||
                normalized == ProfileQaSelector.Normalize(english))
            {
                return string.Equals(language, AtsLanguageDetector.English,
                    StringComparison.OrdinalIgnoreCase)
                    ? english
                    : portuguese;
            }
        }

        return keyword;
    }

    /// <summary>Alguma forma conhecida do termo aparece no texto normalizado?</summary>
    public static bool IsPresentIn(string keyword, string normalizedText) =>
        Forms(keyword).Any(form =>
            normalizedText.Contains(ProfileQaSelector.Normalize(form)));

    // Tradução de tokens comuns de frases da stack, para a presença
    // não depender do idioma: "Ferramentas de IA (GitHub Copilot...)"
    // está presente num ATS que diz "AI-powered development tools
    // (GitHub Copilot...)". Sem isso a cobertura marcava ausência
    // falsa e a injeção poderia enfiar a frase em português num
    // currículo em inglês.
    private static readonly Dictionary<string, string> TokenTranslations = new()
    {
        ["ferramentas"] = "tools", ["ferramenta"] = "tool",
        ["integracao"] = "integration", ["integracoes"] = "integrations",
        ["entrega"] = "delivery", ["continua"] = "continuous",
        ["controle"] = "control", ["versionamento"] = "versioning",
        ["modelagem"] = "modeling", ["dados"] = "data",
        ["consultas"] = "queries", ["consulta"] = "query",
        ["seguranca"] = "security", ["informacao"] = "information",
        ["testes"] = "tests", ["teste"] = "test",
        ["automatizados"] = "automated", ["automatizado"] = "automated",
        ["arquitetura"] = "architecture", ["aplicacoes"] = "applications",
        ["aplicacao"] = "application", ["desenvolvimento"] = "development",
        ["experiencia"] = "experience", ["conhecimento"] = "knowledge",
        ["gestao"] = "management", ["sistemas"] = "systems",
        ["sistema"] = "system", ["nuvem"] = "cloud",
        ["ingles"] = "english", ["fluente"] = "fluent",
        ["avancado"] = "advanced", ["avancada"] = "advanced",
        ["nivel"] = "level",
        ["microsservicos"] = "microservices", ["relacional"] = "relational",
        ["mensageria"] = "messaging", ["filas"] = "queues",
        ["autenticacao"] = "authentication", ["autorizacao"] = "authorization",
        ["criptografia"] = "encryption", ["observabilidade"] = "observability",
        ["infraestrutura"] = "infrastructure", ["codigo"] = "code",
        ["qualidade"] = "quality", ["desempenho"] = "performance",
        ["automacao"] = "automation", ["processos"] = "processes"
    };

    private static readonly Dictionary<string, string> ReverseTokenTranslations =
        TokenTranslations.GroupBy(pair => pair.Value).ToDictionary(g => g.Key, g => g.First().Key);

    private static readonly Regex UnicodeEscape = new(
        @"\\u([0-9a-fA-F]{4})", RegexOptions.Compiled);

    /// <summary>
    /// Normaliza texto vindo de JSON serializado: o encoder padrão
    /// escapa acentos como \uXXXX ("Microsservi\u00e7os"), e sem
    /// decodificar a cobertura marcava termo acentuado presente como
    /// ausente. Decodifica os escapes e normaliza.
    /// </summary>
    public static string NormalizeJsonText(string? json) =>
        ProfileQaSelector.Normalize(UnicodeEscape.Replace(
            json ?? string.Empty,
            match => ((char)int.Parse(
                match.Groups[1].Value,
                NumberStyles.HexNumber,
                CultureInfo.InvariantCulture)).ToString()));

    /// <summary>
    /// Todos os tokens significativos do termo aparecem no texto, em
    /// qualquer um dos dois idiomas (token técnico é neutro).
    /// </summary>
    public static bool AllTokensPresent(string keyword, string normalizedText)
    {
        var tokens = ProfileQaSelector.Terms(keyword);
        return tokens.Count > 0 && tokens.All(token =>
            normalizedText.Contains(token) ||
            (TokenTranslations.TryGetValue(token, out var english) &&
             normalizedText.Contains(english)) ||
            (ReverseTokenTranslations.TryGetValue(token, out var portuguese) &&
             normalizedText.Contains(portuguese)));
    }
}

/// <summary>
/// Título profissional do candidato no idioma do currículo. Só traduz
/// títulos conhecidos; título desconhecido passa como está (quem
/// escreve é o modelo, instruído pelo prompt). Nunca é o cargo da vaga.
/// </summary>
public static class AtsProfessionalTitle
{
    private static readonly (string Portuguese, string English)[] KnownTitles =
    [
        ("Engenheiro de Software Full Stack Sênior", "Senior Full Stack Software Engineer"),
        ("Engenheiro de Software Sênior", "Senior Software Engineer")
    ];

    public static string DefaultFor(string? language) =>
        string.Equals(language, AtsLanguageDetector.English, StringComparison.OrdinalIgnoreCase)
            ? "Senior Full Stack Software Engineer"
            : "Engenheiro de Software Full Stack Sênior";

    public static string Localize(string title, string? language)
    {
        var normalized = ProfileQaSelector.Normalize(title.Trim());
        foreach (var (portuguese, english) in KnownTitles)
        {
            if (normalized == ProfileQaSelector.Normalize(portuguese) ||
                normalized == ProfileQaSelector.Normalize(english))
            {
                return string.Equals(language, AtsLanguageDetector.English,
                    StringComparison.OrdinalIgnoreCase)
                    ? english
                    : portuguese;
            }
        }

        return title;
    }
}

/// <summary>
/// Garantias determinísticas de idioma sobre o payload do modelo: o
/// campo "language" é o detectado (não o que o modelo declarou), as
/// frases de nível de inglês ficam na forma do idioma do currículo e,
/// quando a vaga exige inglês fluente/avançado e o inventário menciona
/// inglês, a frase do nível exigido entra em "languages" mesmo se o
/// modelo esquecer. Vaga que exige só avançado nunca afirma fluência:
/// o nível comprovado do usuário é avançado (2026-12-29).
/// </summary>
public static class AtsLanguageEnforcer
{
    private static readonly (string Portuguese, string English)[] FluentPhrases =
    [
        ("Inglês fluente", "Fluent English"),
        ("inglês fluente", "fluent English"),
        ("Fluência em inglês", "English fluency"),
        ("fluência em inglês", "English fluency"),
        ("Inglês avançado", "Advanced English"),
        ("inglês avançado", "advanced English"),
        ("Nível avançado de inglês", "Advanced English level"),
        ("nível avançado de inglês", "advanced English level")
    ];

    // Vaga exige só avançado: qualquer afirmação de fluência que o
    // modelo copie do inventário desce para avançado (precisão factual).
    private static readonly (string From, string To)[] FluentToAdvancedPhrases =
    [
        ("Inglês fluente", "Inglês avançado"),
        ("inglês fluente", "inglês avançado"),
        ("Fluência em inglês", "Inglês avançado"),
        ("fluência em inglês", "inglês avançado"),
        ("Fluent English", "Advanced English"),
        ("fluent English", "advanced English"),
        ("English fluency", "Advanced English"),
        ("english fluency", "advanced English")
    ];

    public static void ForceLanguage(JsonNode? payload, string language)
    {
        if (payload is not JsonObject root) return;
        root["language"] = language;

        var toEnglish = string.Equals(language, AtsLanguageDetector.English,
            StringComparison.OrdinalIgnoreCase);
        foreach (var (portuguese, english) in FluentPhrases)
        {
            // "target_title" fica de fora: quem o localiza e a guarda
            // de titulo profissional, que precisa reconhecer quando o
            // modelo copiou o cargo da vaga (com "Ingles Fluente" e
            // tudo) para trocar pelo titulo do candidato.
            ReplaceInStrings(root,
                toEnglish ? portuguese : english,
                toEnglish ? english : portuguese,
                skipRootKey: "target_title");
        }
    }

    /// <summary>
    /// Vaga exige inglês fluente: garante a frase em "languages" na
    /// forma do idioma do currículo. Só injeta com menção a inglês no
    /// inventário (sem evidência, sem termo). Retorna se injetou.
    /// </summary>
    public static bool EnsureFluentEnglish(
        JsonNode? payload, string language, string? inventoryText)
    {
        if (payload is not JsonObject root) return false;
        if (string.IsNullOrWhiteSpace(inventoryText)) return false;

        var inventory = ProfileQaSelector.Normalize(inventoryText);
        if (!inventory.Contains("ingles") && !inventory.Contains("english"))
        {
            return false;
        }

        var payloadText = AtsTermEquivalents.NormalizeJsonText(root.ToJsonString());
        if (AtsLanguageDetector.RequiresFluentEnglish(payloadText))
        {
            return false; // já afirma fluência em alguma forma
        }

        if (root["languages"] is not JsonArray languages)
        {
            languages = [];
            root["languages"] = languages;
        }

        languages.Add(AtsTermEquivalents.LocalizedForm("Inglês fluente", language));
        return true;
    }

    /// <summary>
    /// Vaga exige inglês avançado (sem fluência): garante a frase em
    /// "languages" na forma do idioma do currículo e rebaixa qualquer
    /// afirmação de fluência do payload para avançado — o nível
    /// comprovado do usuário é avançado, fluência seria invenção.
    /// Só atua com menção a inglês no inventário. Retorna se alterou.
    /// </summary>
    public static bool EnsureAdvancedEnglish(
        JsonNode? payload, string language, string? inventoryText)
    {
        if (payload is not JsonObject root) return false;
        if (string.IsNullOrWhiteSpace(inventoryText)) return false;

        var inventory = ProfileQaSelector.Normalize(inventoryText);
        if (!inventory.Contains("ingles") && !inventory.Contains("english"))
        {
            return false;
        }

        var changed = false;
        var before = root.ToJsonString();
        foreach (var (from, to) in FluentToAdvancedPhrases)
        {
            ReplaceInStrings(root, from, to, skipRootKey: "target_title");
        }
        if (root.ToJsonString() != before) changed = true;

        var payloadText = AtsTermEquivalents.NormalizeJsonText(root.ToJsonString());
        if (payloadText.Contains("ingles avancado") ||
            payloadText.Contains("advanced english"))
        {
            return changed; // já afirma avançado em alguma forma
        }

        if (root["languages"] is not JsonArray languages)
        {
            languages = [];
            root["languages"] = languages;
        }

        languages.Add(AtsTermEquivalents.LocalizedForm("Inglês avançado", language));
        return true;
    }

    private static void ReplaceInStrings(
        JsonNode node, string from, string to, string? skipRootKey = null)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var key in obj.Select(p => p.Key).ToList())
                {
                    if (key == skipRootKey) continue;
                    if (obj[key] is JsonValue value &&
                        value.TryGetValue<string>(out var text) &&
                        text.Contains(from, StringComparison.OrdinalIgnoreCase))
                    {
                        obj[key] = text.Replace(from, to, StringComparison.OrdinalIgnoreCase);
                    }
                    else if (obj[key] is not null)
                    {
                        ReplaceInStrings(obj[key]!, from, to);
                    }
                }
                break;
            case JsonArray array:
                for (var i = 0; i < array.Count; i++)
                {
                    if (array[i] is JsonValue value &&
                        value.TryGetValue<string>(out var text) &&
                        text.Contains(from, StringComparison.OrdinalIgnoreCase))
                    {
                        array[i] = text.Replace(from, to, StringComparison.OrdinalIgnoreCase);
                    }
                    else if (array[i] is not null)
                    {
                        ReplaceInStrings(array[i]!, from, to);
                    }
                }
                break;
        }
    }
}
