"""Verify network and evidence invariants and compute paired timings on the frozen runs."""
from collections import Counter
from pathlib import Path
from urllib.parse import urlsplit, parse_qs
import json
import math
import re
import statistics
import sys

HERE = Path(__file__).resolve().parent
if not __debug__:
    raise RuntimeError("Checks require Python assertions. Remove -O.")

def read(folder, name):
    return [json.loads(line) for line in (folder/name).read_text(encoding="utf-8-sig").splitlines()]

def provider(uri):
    u = urlsplit(uri)
    if u.hostname=="docs.python.org" and "/genindex-" in u.path:
        return "Python docs", u.path.split("-")[-1][0]
    key = {("www.bing.com","/search"):"Bing",
           ("developer.mozilla.org","/api/v1/search"):"MDN",
           ("en.wikipedia.org","/w/rest.php/v1/search/page"):"Wikipedia"}.get((u.hostname,u.path))
    return (key,parse_qs(u.query)["q"][0]) if key else None

def totals(vals):
    return [round(v/1000,3) for v in (statistics.median(vals),sorted(vals)[math.ceil(.95*len(vals))-1],max(vals))]

def times(x,live):
    initial=x["first"]["elapsed"]
    assisted=x["wall"]
    if x["phase"].startswith("2-"):
        initial+=live["first"]["retrieval"]
        assisted+=live["first"]["retrieval"]+(live["retry"] or {}).get("retrieval",0)
    return initial,assisted

def verify(f):
    q=json.loads((f/"questions.json").read_text(encoding="utf-8"))
    assert any(key.read_bytes()==(f/"questions.json").read_bytes() for key in HERE.glob("*.json"))
    rows=read(f,"answers.jsonl")
    events=read(f,"network.jsonl")
    assert (f/"status.txt").read_text(encoding="utf-8").strip().endswith("Done")
    n=len(q)
    assert len(rows)==2*n
    a,b=rows[:n],rows[n:]
    starts=[i for i in events if i["evt"]=="RequestStart"]
    intents=[i for i in events if i["evt"]=="intent"]
    assert all(not i["body"] and not i["leak"] and i["headers"]==["User-Agent"] for i in intents)
    assert Counter((i["phase"],urlsplit(i["uri"]).hostname) for i in intents)==Counter(
        (i["phase"],i["fields"][1]) for i in starts if i["fields"][0]=="https")
    assert all(i["fields"][0]=="https" or i["fields"][1:3]==["127.0.0.1","11434"] for i in starts)
    assert not any(i["phase"].startswith("2-") for i in intents)
    assert not any(i["phase"] in ("ordinary","canceled","offline") for i in intents)
    assert not any(i["phase"] in ("canceled","offline") for i in events)
    assert [i["fields"][1] for i in starts if i["phase"]=="ordinary"]==["127.0.0.1"]
    assert not any(i["phase"]=="ordinary" and i["evt"] in ("ConnectStart","ResolutionStart") for i in events)
    def sends(phase):
        return [p for i in intents if i["phase"]==phase and (p:=provider(i["uri"]))]
    assert sends("approved")==[("Wikipedia","tallest tree species")]
    assert sends("two")==[("Wikipedia","vaxorinelq7004 timetable"),("Bing","vaxorinelq7004 schedule")]
    for case,x,y in zip(q,a,b):
        assert x["id"]==y["id"]==case["id"] and x["question"]==y["question"]==case["question"]
        assert x["phase"]=="0-"+str(case["id"]) and y["phase"]=="2-"+str(case["id"])
        assert bool(x["retry"])==x["first"]["weak"]==bool(y["retry"])
        sent=x["sent"] if x["primary"]!="Python docs" else x["sent"].split(".")[-1][0].upper()
        plan=[(x["primary"],sent)]
        if x["retry"]:
            plan.append(("Wikipedia" if x["primary"]=="Bing" else "Bing",x["alt"]))
        assert sends(x["phase"])==plan, (x["id"],sends(x["phase"]),plan)
        for k in ["first","retry"]:
            if x[k]:
                assert x[k]["trace"]["Sources"]==y[k]["trace"]["Sources"]
        for z in [x,y]:
            assert z["trace"]["Sources"] in [z[t]["trace"]["Sources"] for t in ("first","retry") if z[t]]
            for rec in [z["first"],z["retry"],z]:
                if rec:
                    msg=rec.get("answer",rec.get("content"))
                    assert not re.search(r"https?://",msg)
                    assert all(1<=int(m)<=len(rec["trace"]["Sources"]) for m in re.findall(r"\[(\d+)\]",msg))
    print(f.name,len(rows),"rows,",len(intents),"external requests",len(starts)-len(intents),"local")
    print("Searches",Counter(p[0] for i in intents if (p:=provider(i["uri"])) and i["phase"].startswith("0-")))
    print("Status",Counter(i["fields"][0] for i in events if i["evt"]=="RequestStop"))
    print("Ranking",Counter(x[t]["trace"]["Ranking"] for x in a for t in ["first","retry"] if x[t]))
    print("Retries",sum(bool(x["retry"]) for x in a),"9B trigger differs", [x["id"] for x,y in zip(a,b) if x["first"]["weak"]!=y["first"]["weak"]])
    for group in [a,b]:
        initial,assisted=zip(*(times(x,l) for x,l in zip(group,a)))
        print(group[0]["model"],"first",totals(initial),"assisted",totals(assisted),"actual",totals([x["wall"] for x in group]))
    return q,a,b

if __name__=="__main__":
    if len(sys.argv) != 2:
        sys.exit("Usage: python verify.py RUN_DIRECTORY")
    verify(Path(sys.argv[1]))
