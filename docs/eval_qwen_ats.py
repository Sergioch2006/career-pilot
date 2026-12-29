import json, sqlite3, time, urllib.request, urllib.error, re, os, sys, unicodedata

BASE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT = os.path.join(BASE, "docs", "eval-output", "eval-qwen")
os.makedirs(OUT, exist_ok=True)

# Config lida em processo; chaves nunca impressas.
cfg = {}
for name in ["appsettings.json", "appsettings.Development.json"]:
    p = os.path.join(BASE, "src", "backend", name)
    if os.path.exists(p):
        with open(p, encoding="utf-8-sig") as f:
            cfg.update(json.load(f))

def find_providers(obj, path=""):
    found = {}
    if isinstance(obj, dict):
        # provider entry: has Model + (ApiKey or Endpoint)
        keys = {k.lower(): k for k in obj}
        if "model" in keys and ("apikey" in keys or "endpoint" in keys):
            found[path] = obj
        for k, v in obj.items():
            found.update(find_providers(v, path + "/" + k))
    return found

providers = find_providers(cfg)
def pick(*names):
    for path, p in providers.items():
        low = path.lower()
        if any(n in low for n in names):
            return p
    return None

def get(p, *names):
    if not p: return None
    for k, v in p.items():
        if k.lower() in names:
            return v
    return None

qwen = pick("qwen")
deep = pick("deepseek")
print("providers:", [p for p in providers])
print("qwen model:", get(qwen, "model"), "endpoint set:", bool(get(qwen, "endpoint")))
print("deepseek model:", get(deep, "model"), "endpoint set:", bool(get(deep, "endpoint")))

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

con = sqlite3.connect("file:" + os.path.join(BASE, "src", "backend", "careerpilot.db") + "?mode=ro", uri=True)
con.row_factory = sqlite3.Row
cols = [r[1] for r in con.execute("PRAGMA table_info(JobOffers)")]
print("job cols:", cols)
jobs = con.execute("SELECT Id, Title, Company FROM JobOffers ORDER BY Id").fetchall()
for j in jobs:
    print("JOB", j["Id"], j["Company"], "|", j["Title"])
tables = [r[0] for r in con.execute("SELECT name FROM sqlite_master WHERE type='table'")]
print("tables:", tables)
ptable = [t for t in tables if "profile" in t.lower() and "qa" not in t.lower()][0]
profile = con.execute(f"SELECT * FROM \"{ptable}\" ORDER BY Id DESC LIMIT 1").fetchone()
pcols = profile.keys()
print("profile cols:", list(pcols))

TARGETS = []
for j in jobs:
    c = (j["Company"] or "").lower()
    if "amcom" in c or "magazine" in c or "magalog" in c or c.strip() in ("ci&t", "ci&t".lower()) or "ci&t" in c:
        TARGETS.append(j["Id"])
print("targets:", TARGETS)
if "--probe" in sys.argv:
    sys.exit(0)

def norm(s):
    s = unicodedata.normalize("NFKD", s or "")
    return "".join(ch for ch in s if not unicodedata.combining(ch)).lower()

MUST_NOT = ["aks", "datadog", "sap s/4hana", "blazor", "mqtt", "kafka", "kubernetes", "next.js"]
MUST_HAVE = ["python", "rpa", "ingles fluente", "entity framework", "docker"]

def call(provider, model, system, user):
    endpoint = (get(provider, "endpoint") or "").rstrip("/")
    if not endpoint.endswith("/chat/completions"):
        endpoint = endpoint + ("/chat/completions" if endpoint.endswith("/v1") or "compatible-mode" in endpoint else "/v1/chat/completions")
    body = json.dumps({
        "model": model,
        "messages": [{"role": "system", "content": system}, {"role": "user", "content": user}],
        "response_format": {"type": "json_object"},
    }).encode()
    req = urllib.request.Request(endpoint, data=body, headers={
        "Content-Type": "application/json",
        "Authorization": "Bearer " + (get(provider, "apikey") or ""),
    })
    t0 = time.time()
    try:
        with urllib.request.urlopen(req, timeout=300) as r:
            data = json.load(r)
        return data, time.time() - t0, None
    except urllib.error.HTTPError as e:
        return None, time.time() - t0, f"HTTP {e.code}: {e.read().decode(errors='replace')[:400]}"
    except Exception as e:
        return None, time.time() - t0, str(e)[:400]

CANDIDATES = [
    ("qwen-plus (atual)", qwen, get(qwen, "model"), 0.40, 1.20),
    ("qwen4-35b-a3b", qwen, "qwen4-35b-a3b", 0.06, 0.36),
    ("qwen3.7-flash", qwen, "qwen3.7-flash", 0.03, 0.13),
    ("qwen3.8-flash", qwen, "qwen3.8-flash", 0.15, 0.47),
    ("deepseek-flash", deep, get(deep, "model") or "deepseek-flash", 0.15, 0.60),
]

results = []
for job_id in TARGETS:
    job = con.execute("SELECT * FROM JobOffers WHERE Id=?", (job_id,)).fetchone()
    jd = dict(job)
    user = f"""## Vaga Alvo
Cargo: {jd.get('Title')}
Empresa: {jd.get('Company')}
Descrição: {jd.get('Description')}
Requisitos extraídos: {jd.get('RequirementsJson') or '(não disponível)'}

## Currículo Base do Candidato
Nome: {profile['FullName'] if 'FullName' in pcols else ''}
Email: {profile['Email'] if 'Email' in pcols else ''}
Texto completo:
{profile['RawText']}

## Respostas Complementares (ProfileQA)
(nenhuma)

## Aprendizados / Marcos Técnicos Selecionados para Injetar (ProjectMilestones)
(nenhum marco adicional selecionado)"""
    for label, provider, model, pin, pout in CANDIDATES:
        if provider is None:
            results.append({"job": jd.get('Company'), "model": label, "error": "provider ausente"})
            continue
        data, elapsed, err = call(provider, model, SYSTEM, user)
        rec = {"job_id": job_id, "job": jd.get('Company'), "title": jd.get('Title'),
               "model_label": label, "model_id": model, "latency_s": round(elapsed, 1)}
        if err:
            rec["error"] = err
            print(rec)
            results.append(rec)
            continue
        text = data["choices"][0]["message"]["content"]
        usage = data.get("usage") or {}
        rec["usage"] = usage
        rec["cost_usd"] = round((usage.get("prompt_tokens", 0) * pin + usage.get("completion_tokens", 0) * pout) / 1e6, 5)
        slug = re.sub(r"[^a-z0-9]+", "-", norm(jd.get('Company') + "-" + label)).strip("-")
        with open(os.path.join(OUT, slug + ".json"), "w", encoding="utf-8") as f:
            f.write(text)
        try:
            cleaned = re.sub(r"^```(json)?|```$", "", text.strip(), flags=re.M).strip()
            payload = json.loads(cleaned)
            rec["json_ok"] = True
            rec["language"] = payload.get("language")
            rec["target_title"] = payload.get("target_title")
            rec["skills"] = len(payload.get("skills") or [])
            exps = payload.get("experiences") or []
            rec["experiences"] = len(exps)
            rec["companies"] = [e.get("company") for e in exps]
            rec["bullets"] = sum(len(e.get("bullets") or []) for e in exps)
            rec["words"] = len(json.dumps(payload, ensure_ascii=False).split())
            flat = norm(json.dumps(payload, ensure_ascii=False))
            rec["must_not_present"] = [t for t in MUST_NOT if t in flat]
            rec["must_have_present"] = [t for t in MUST_HAVE if t in flat]
            rec["must_have_missing"] = [t for t in MUST_HAVE if t not in flat]
        except Exception as e:
            rec["json_ok"] = False
            rec["parse_error"] = str(e)[:200]
        print(json.dumps(rec, ensure_ascii=False))
        results.append(rec)

with open(os.path.join(OUT, "summary.json"), "w", encoding="utf-8") as f:
    json.dump(results, f, ensure_ascii=False, indent=1)
print("DONE", len(results))
