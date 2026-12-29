import json, sqlite3, time, urllib.request, urllib.error, re, unicodedata, os, sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT = os.path.join(ROOT, "docs", "eval-output", "eval-thinking-off")
os.makedirs(OUT, exist_ok=True)

# Config lida internamente; chaves nunca impressas.
cfg = None
for name in ["appsettings.Development.json", "appsettings.json"]:
    for base in [os.path.join(ROOT, "src", "backend"), ROOT]:
        p = os.path.join(base, name)
        if os.path.exists(p):
            with open(p, encoding="utf-8-sig") as f:
                cfg = json.load(f)
            break
    if cfg: break

def find_providers(obj):
    if isinstance(obj, dict):
        if "Providers" in obj and isinstance(obj["Providers"], dict):
            return obj["Providers"]
        for v in obj.values():
            r = find_providers(v)
            if r: return r
    return None

providers = find_providers(cfg) or {}
def prov(*names):
    for n in names:
        for k, v in providers.items():
            if k.lower() == n.lower() and isinstance(v, dict):
                return v
    return {}
qwen_cfg = prov("Qwen")
ds_cfg = prov("DeepSeek")

def endpoint(cfgp, default):
    ep = (cfgp.get("Endpoint") or cfgp.get("endpoint") or default).rstrip("/")
    if ep.endswith("/chat/completions"):
        return ep
    return ep + "/chat/completions"

QWEN_URL = endpoint(qwen_cfg, "https://dashscope-intl.aliyuncs.com/compatible-mode/v1")
DS_URL = endpoint(ds_cfg, "https://api.deepseek.com/v1")
QWEN_KEY = qwen_cfg.get("ApiKey") or qwen_cfg.get("apiKey")
DS_KEY = ds_cfg.get("ApiKey") or ds_cfg.get("apiKey")

SYSTEM = """Você é um especialista em currículos otimizados para sistemas ATS (Applicant Tracking Systems) seguindo a skill ats-resume-enhancer.
Adapte o currículo do candidato para a vaga informada usando:
1) Fatos reais do currículo base e das respostas de ProfileQA.
2) Os aprendizados/marcos técnicos selecionados pelo candidato (quando fornecidos), integrando-os de forma natural nos bullets das experiências profissionais e/ou em "skills".
Nunca invente experiências que não estejam no currículo ou nos marcos selecionados.

REGRA OBRIGATÓRIA DE IDIOMA:
- Identifique o idioma da descrição da vaga.
- Se a vaga estiver em INGLÊS, defina "language": "en" e escreva TODO o currículo em INGLÊS (traduzindo inclusive os marcos selecionados para inglês técnico natural).
- Se a vaga estiver em PORTUGUÊS, defina "language": "pt" e escreva TODO o currículo em PORTUGUÊS.

REGRAS ATS:
- Extraia as palavras-chave exatas (hard skills e termos arquiteturais) da vaga alvo.
- Layout limpo de coluna única, sem gráficos, tabelas complexas ou ícones.
- Bullet points no formato Ação + Tecnologia + Resultado.
- NÃO inclua seção de projetos relevantes: o currículo tem apenas resumo, competências, experiências profissionais, formação e idiomas. Aprendizados selecionados entram nos bullets das experiências e/ou em "skills".
- ORÇAMENTO (recorte rico, alvo de 2 páginas completas, até 3 — nunca 1 página enxuta):
  resumo de 5 a 6 linhas cobrindo os requisitos obrigatórios; entre 24 e 32 skills;
  TODAS as experiências profissionais do currículo base entram, em ordem cronológica reversa
  (a triagem automatizada calcula anos de experiência pelas datas — omitir empresas antigas
  faz a carreira parecer mais curta que o resumo afirma). As 4 primeiras
  (mais recentes/relevantes) com 4 a 6 bullets; as demais com 2 a
  3 bullets, sempre com resultado mensurável quando o inventário traz um.
- TERMINOLOGIA EXATA (triagem automatizada da empresa): para cada requisito obrigatório,
  desejável e termo da stack da vaga para o qual o inventário traz evidência, use a grafia
  EXATA da vaga em "skills" e em pelo menos um bullet ou no resumo — incluindo sigla e forma
  expandida quando a vaga usa as duas (ex.: "CI/CD (integração e entrega contínua)",
  "RPA (automação robótica de processos) com UiPath", "APIs REST", "modelagem de dados e
  consultas SQL", "Git e controle de versionamento"). Diferencial desejável que o candidato
  possui (ex.: Python, RPA) entra em skills e em bullet da experiência onde foi usado.
  Se a vaga exige "inglês fluente" e o inventário comprova comunicação diária em inglês em
  equipes internacionais, escreva exatamente "Inglês fluente" no resumo e em "languages".
- SEM EVIDÊNCIA, SEM TERMO: requisito sem evidência no inventário não entra, nem como skill
  nem disfarçado em bullet (ex.: se o inventário diz SAP HANA, não escreva SAP S/4HANA;
  AKS, Datadog ou cliente específico só entram se o inventário os afirma).
- RELEVÂNCIA: dentro de cada experiência, ordene os bullets pelos requisitos da vaga primeiro.
  O perfil é um inventário completo; o currículo enviado é o recorte desta vaga — recorte
  significa priorizar, não esvaziar.
- "target_title" é o TÍTULO PROFISSIONAL DO CANDIDATO, extraído da headline do currículo base
  (ex.: "Engenheiro de Software Full Stack Sênior"), traduzido se o currículo for em inglês.
  NUNCA use o cargo/título da vaga nem o nome da empresa em "target_title".
- Responda EXCLUSIVAMENTE com JSON válido neste formato:
{
  "language": "en|pt",
  "full_name": "...",
  "target_title": "...",
  "contact_line": "Email | LinkedIn | Location",
  "summary": "...",
  "skills": ["..."],
  "experiences": [
    {
      "role": "...",
      "company": "...",
      "period": "...",
      "bullets": ["..."]
    }
  ],
  "education": ["..."],
  "languages": ["..."]
}"""

con = sqlite3.connect(f"file:{ROOT}\\src\\backend\\careerpilot.db?mode=ro", uri=True)
con.row_factory = sqlite3.Row
tables = [r[0] for r in con.execute("SELECT name FROM sqlite_master WHERE type='table'")]
# Descobre tabelas de vagas/perfil pelos nomes
job_table = next(t for t in tables if t.lower() in ("jobs", "joboffers", "job_offers"))
prof_table = next(t for t in tables if "profile" in t.lower() and "qa" not in t.lower())
jcols = [r[1] for r in con.execute(f"PRAGMA table_info({job_table})")]
pcols = [r[1] for r in con.execute(f"PRAGMA table_info({prof_table})")]
def col(cols, *cands):
    for c in cands:
        for x in cols:
            if x.lower() == c.lower(): return x
    return None
summary = json.load(open(os.path.join(ROOT, "docs", "eval-output", "eval-thinking-off", "summary.json"), encoding="utf-8"))
job_ids = sorted({x["job_id"] for x in summary})
jobs = []
for jid in job_ids:
    row = con.execute(f"SELECT * FROM {job_table} WHERE {col(jcols,'Id')} = ?", (jid,)).fetchone()
    jobs.append(dict(row))
prof_rows = [dict(r) for r in con.execute(f"SELECT * FROM {prof_table}")]
active_col = col(pcols, "IsActive", "Active")
profile = next((p for p in prof_rows if active_col and p.get(active_col)), prof_rows[0])

def g(d, cols, *cands):
    c = col(cols, *cands)
    return d.get(c) if c else None

def norm(s):
    s = unicodedata.normalize("NFKD", (s or "").lower())
    return "".join(c for c in s if not unicodedata.combining(c))

MUST_NOT = ["aks", "datadog", "sap s/4hana", "blazor", "mqtt", "kafka", "kubernetes", "next.js"]
MUST_HAVE = ["python", "rpa", "ingles fluente", "entity framework", "docker"]

def call(url, key, payload):
    req = urllib.request.Request(url, data=json.dumps(payload).encode("utf-8"),
        headers={"Content-Type": "application/json", "Authorization": f"Bearer {key}"})
    t0 = time.time()
    try:
        with urllib.request.urlopen(req, timeout=600) as resp:
            body = json.loads(resp.read().decode("utf-8"))
        return body, time.time() - t0, None
    except urllib.error.HTTPError as e:
        return None, time.time() - t0, f"HTTP {e.code}: {e.read().decode('utf-8', 'replace')[:500]}"
    except Exception as e:
        return None, time.time() - t0, str(e)[:500]

results = []
for job in jobs:
    title = g(job, jcols, "Title"); company = g(job, jcols, "Company")
    desc = g(job, jcols, "Description"); reqs = g(job, jcols, "RequirementsJson")
    user = f"""## Vaga Alvo
Cargo: {title}
Empresa: {company}
Descrição: {desc}
Requisitos extraídos: {reqs or "(não disponível)"}

## Currículo Base do Candidato
Nome: {g(profile, pcols, 'FullName') or "(extrair do texto)"}
Email: {g(profile, pcols, 'Email') or "(extrair do texto)"}
Texto completo:
{g(profile, pcols, 'RawText')}

## Respostas Complementares (ProfileQA)
(nenhuma)

## Aprendizados / Marcos Técnicos Selecionados para Injetar (ProjectMilestones)
(nenhum marco adicional selecionado)"""
    slug = re.sub(r"[^a-z0-9]+", "-", norm(company)).strip("-")
    variants = [
        ("qwen4-35b-a3b-nothink", QWEN_URL, QWEN_KEY,
         {"model": "qwen4-35b-a3b", "enable_thinking": False}, (0.06, 0.36)),
        ("deepseek-flash-nothink", DS_URL, DS_KEY,
         {"model": "deepseek-flash", "thinking": {"type": "disabled"}}, (0.15, 0.60)),
    ]
    for label, url, key, extra, (pin, pout) in variants:
        payload = {"messages": [{"role": "system", "content": SYSTEM},
                                {"role": "user", "content": user}],
                   "response_format": {"type": "json_object"}, **extra}
        body, latency, err = call(url, key, payload)
        rec = {"job_id": g(job, jcols, "Id"), "job": company, "title": title,
               "model_label": label, "latency_s": round(latency, 1), "error": err}
        if body:
            usage = body.get("usage", {})
            rec["usage"] = usage
            rec["cost_usd"] = round(usage.get("prompt_tokens", 0)/1e6*pin +
                                    usage.get("completion_tokens", 0)/1e6*pout, 6)
            text = body["choices"][0]["message"].get("content") or ""
            with open(os.path.join(OUT, f"{slug}-{label}.json"), "w", encoding="utf-8") as f:
                f.write(text)
            try:
                data = json.loads(re.sub(r"^```(?:json)?|```$", "", text.strip(), flags=re.M))
                rec["json_ok"] = True
                rec["language"] = data.get("language")
                rec["target_title"] = data.get("target_title")
                rec["skills"] = len(data.get("skills", []))
                exps = data.get("experiences", [])
                rec["experiences"] = len(exps)
                rec["companies"] = [e.get("company") for e in exps]
                rec["bullets"] = sum(len(e.get("bullets", [])) for e in exps)
                rec["words"] = len(json.dumps(data, ensure_ascii=False).split())
                flat = norm(json.dumps(data, ensure_ascii=False))
                rec["must_not_present"] = [t for t in MUST_NOT if t in flat]
                rec["must_have_present"] = [t for t in MUST_HAVE if t in flat]
                rec["must_have_missing"] = [t for t in MUST_HAVE if t not in flat]
                rec["sap_hana"] = "sap hana" in flat
            except Exception as e:
                rec["json_ok"] = False; rec["parse_error"] = str(e)[:200]
        results.append(rec)
        print(json.dumps({k: rec.get(k) for k in
              ["job", "model_label", "latency_s", "cost_usd", "json_ok", "words",
               "skills", "bullets", "must_not_present", "must_have_missing", "error"]},
              ensure_ascii=False), flush=True)

with open(os.path.join(OUT, "summary.json"), "w", encoding="utf-8") as f:
    json.dump(results, f, ensure_ascii=False, indent=1)
print("DONE", len(results))
