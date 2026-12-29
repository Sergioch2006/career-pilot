import json, sqlite3, time, urllib.request, urllib.error, re, unicodedata, os

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT = os.path.join(ROOT, "docs", "eval-output", "eval-helium")
os.makedirs(OUT, exist_ok=True)

# Prompt identico aos evals anteriores (extraido do script, sem duplicar)
src = open(os.path.join(ROOT, "docs", "eval_thinking_off.py"), encoding="utf-8").read()
SYSTEM = re.search(r'SYSTEM = """(.*?)"""', src, re.S).group(1)

# Chave Google lida em processo; nunca impressa
cfg = json.load(open(os.path.join(ROOT, "src", "backend", "appsettings.Development.json"), encoding="utf-8-sig"))
def find_providers(o):
    if isinstance(o, dict):
        if isinstance(o.get("Providers"), dict): return o["Providers"]
        for v in o.values():
            r = find_providers(v)
            if r: return r
providers = find_providers(cfg) or {}
google = next((v for k, v in providers.items() if k.lower() == "google"), {})
KEY = google.get("ApiKey") or google.get("apiKey")
print("google provider model atual:", google.get("Model"), "| key set:", bool(KEY))

con = sqlite3.connect(f"file:{ROOT}\\src\\backend\\careerpilot.db?mode=ro", uri=True)
con.row_factory = sqlite3.Row
summary = json.load(open(os.path.join(ROOT, "docs", "eval-output", "eval-helium", "summary.json"), encoding="utf-8"))
job_ids = sorted({x["job_id"] for x in summary})
jobs = [dict(con.execute("SELECT * FROM JobOffers WHERE Id=?", (j,)).fetchone()) for j in job_ids]
prof = dict(con.execute("SELECT * FROM Profiles WHERE IsActive=1").fetchone()) if \
    con.execute("SELECT name FROM sqlite_master WHERE type='table' AND name='Profiles'").fetchone() else None
if prof is None:
    tables = [r[0] for r in con.execute("SELECT name FROM sqlite_master WHERE type='table'")]
    pt = next(t for t in tables if "profile" in t.lower() and "qa" not in t.lower())
    rows = [dict(r) for r in con.execute(f"SELECT * FROM {pt}")]
    prof = next((p for p in rows if p.get("IsActive")), rows[0])

def norm(s):
    s = unicodedata.normalize("NFKD", (s or "").lower())
    return "".join(c for c in s if not unicodedata.combining(c))

MUST_NOT = ["aks", "datadog", "sap s/4hana", "blazor", "mqtt", "kafka", "kubernetes", "next.js"]
MUST_HAVE = ["python", "rpa", "ingles fluente", "entity framework", "docker"]
PIN, POUT = 1.50, 7.50  # Helium lista US$/M

def call(level, user):
    url = "https://generativelanguage.googleapis.com/v1beta/models/gemini-helium:generateContent"
    payload = {
        "systemInstruction": {"parts": [{"text": SYSTEM}]},
        "contents": [{"role": "user", "parts": [{"text": user}]}],
        "generationConfig": {
            "responseMimeType": "application/json",
            "thinkingConfig": {"thinkingLevel": level},
        },
    }
    req = urllib.request.Request(url, data=json.dumps(payload).encode(),
        headers={"Content-Type": "application/json", "x-goog-api-key": KEY})
    t0 = time.time()
    try:
        with urllib.request.urlopen(req, timeout=600) as r:
            return json.loads(r.read().decode()), time.time() - t0, None
    except urllib.error.HTTPError as e:
        return None, time.time() - t0, f"HTTP {e.code}: {e.read().decode(errors='replace')[:500]}"
    except Exception as e:
        return None, time.time() - t0, str(e)[:500]

def req_terms(reqs_json):
    terms = []
    try:
        data = json.loads(reqs_json) if reqs_json else {}
        def walk(o):
            if isinstance(o, dict):
                for v in o.values(): walk(v)
            elif isinstance(o, list):
                for v in o: walk(v)
            elif isinstance(o, str) and 2 < len(o) <= 60:
                terms.append(o)
        walk(data)
    except Exception:
        pass
    return terms

results = []
for job in jobs:
    user = f"""## Vaga Alvo
Cargo: {job.get('Title')}
Empresa: {job.get('Company')}
Descrição: {job.get('Description')}
Requisitos extraídos: {job.get('RequirementsJson') or '(não disponível)'}

## Currículo Base do Candidato
Nome: {prof.get('FullName') or '(extrair do texto)'}
Email: {prof.get('Email') or '(extrair do texto)'}
Texto completo:
{prof.get('RawText')}

## Respostas Complementares (ProfileQA)
(nenhuma)

## Aprendizados / Marcos Técnicos Selecionados para Injetar (ProjectMilestones)
(nenhum marco adicional selecionado)"""
    slug = re.sub(r"[^a-z0-9]+", "-", norm(job.get('Company'))).strip("-")
    terms = req_terms(job.get('RequirementsJson'))
    for level in ["minimal", "low"]:
        body, latency, err = call(level, user)
        rec = {"job": job.get('Company'), "title": job.get('Title'),
               "model_label": f"gemini-helium-{level}", "latency_s": round(latency, 1), "error": err}
        if body:
            usage = body.get("usageMetadata", {})
            rec["usage"] = usage
            pin_tok = usage.get("promptTokenCount", 0)
            out_tok = usage.get("candidatesTokenCount", 0) + usage.get("thoughtsTokenCount", 0)
            rec["cost_usd"] = round(pin_tok / 1e6 * PIN + out_tok / 1e6 * POUT, 6)
            cand = (body.get("candidates") or [{}])[0]
            rec["finish_reason"] = cand.get("finishReason")
            text = "".join(p.get("text", "") for p in cand.get("content", {}).get("parts", []))
            with open(os.path.join(OUT, f"{slug}-helium-{level}.json"), "w", encoding="utf-8") as f:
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
                rec["ellevo_ok"] = "ellevo" in flat and "elievo" not in flat
                if terms:
                    hit = [t for t in terms if norm(t) in flat]
                    rec["req_coverage"] = f"{len(hit)}/{len(terms)}"
                    rec["req_missing"] = [t for t in terms if norm(t) not in flat][:12]
            except Exception as e:
                rec["json_ok"] = False; rec["parse_error"] = str(e)[:200]
        results.append(rec)
        print(json.dumps({k: rec.get(k) for k in
              ["job", "model_label", "latency_s", "cost_usd", "json_ok", "language", "words",
               "skills", "experiences", "bullets", "must_not_present", "must_have_missing",
               "sap_hana", "ellevo_ok", "req_coverage", "error"]}, ensure_ascii=False), flush=True)

json.dump(results, open(os.path.join(OUT, "summary.json"), "w", encoding="utf-8"), ensure_ascii=False, indent=1)
print("DONE", len(results))
