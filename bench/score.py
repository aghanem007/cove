"""Recompute the paired results from the compact review ledgers, without a model."""
import csv
import json
from pathlib import Path
from verify import totals

HERE = Path(__file__).resolve().parent


def table(filename, separator=","):
    with (HERE / filename).open(encoding="utf-8", newline="") as stream:
        return list(csv.DictReader(stream, delimiter=separator))


def report(run, questions):
    cases = json.loads((HERE / questions).read_text(encoding="utf-8"))
    reviews = table(run + ".tsv", "\t")
    timing = table(run + "-times.csv")
    ids = [q["id"] for q in cases]
    assert ids == list(range(1, len(cases) + 1))
    for rows in (reviews, timing):
        assert ids == [int(r["id"]) for r in rows]

    required = [len(q["facts"]) if q["kind"] == "answer" else 0 for q in cases]
    print(run, len(cases), "questions,", sum(int(t["retry"]) for t in timing), "retries")
    for column in ("4Bfirst", "4Bend", "9Bfirst", "9Bend"):
        scores = [tuple(map(int, r[column].split("/"))) for r in reviews]
        complete = 0
        for needed, (covered, supported, claimed) in zip(required, scores):
            assert 0 <= covered <= needed and 0 <= supported <= claimed
            complete += int(needed > 0 and covered == needed and supported == claimed)
        facts, support, claims = map(sum, zip(*scores))
        ms = [float(t[column]) for t in timing]
        assert min(ms) > 0
        median, p95, _ = totals(ms)
        print(f"{column:8} facts {facts}/{sum(required)}  complete {complete}/{sum(map(bool, required))}"
              f"  supported {support}/{claims}  median {median:.2f}s  p95 {p95:.2f}s")


if __name__ == "__main__":
    report("final", "questions.json")
    report("holdout", "holdout.json")
