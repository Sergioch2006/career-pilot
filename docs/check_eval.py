import glob, json, os
BASE=os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
for f in sorted(glob.glob(os.path.join(BASE,"docs","eval-output","eval-qwen","*qwen4*.json"))):
    d=json.load(open(f,encoding="utf-8-sig"))
    print(os.path.basename(f), len(json.dumps(d,ensure_ascii=False).split()))
s=json.load(open(os.path.join(BASE,"docs","eval-output","eval-thinking-off","summary.json"),encoding="utf-8"))
for r in s: print(r["job"], r["model_label"], r.get("language"), r.get("target_title"), r.get("experiences"), r.get("sap_hana"), r["usage"].get("completion_tokens"), r["usage"].get("completion_tokens_details"))
