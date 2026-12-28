#!/usr/bin/env python3
import csv
import os
import re
import sys
from pathlib import Path


REGRESSION_THRESHOLD = 0.10
PARAMETER_COLUMNS = ("Count", "ItemCount", "OrderCount")
MEAN_PATTERN = re.compile(r"^\s*([\d.,]+)\s*(ps|ns|us|µs|μs|ms|s)\s*$")
UNIT_TO_NANOSECONDS = {
    "ps": 0.001,
    "ns": 1,
    "us": 1_000,
    "µs": 1_000,
    "μs": 1_000,
    "ms": 1_000_000,
    "s": 1_000_000_000,
}


def read_reports(results_directory):
    reports = {}
    for report_path in Path(results_directory).glob("*-report.csv"):
        with report_path.open(newline="", encoding="utf-8-sig") as report_file:
            rows = list(csv.DictReader(report_file))
        reports[report_path.name] = rows
    return reports


def row_key(row):
    return tuple(row.get(column, "") for column in ("Method", *PARAMETER_COLUMNS))


def mean_in_nanoseconds(value):
    match = MEAN_PATTERN.match(value or "")
    if match is None:
        raise ValueError(f"Unrecognized BenchmarkDotNet mean value: {value!r}")
    amount = float(match.group(1).replace(",", ""))
    return amount * UNIT_TO_NANOSECONDS[match.group(2)]


def compare_reports(base_directory, pr_directory):
    base_reports = read_reports(base_directory)
    pr_reports = read_reports(pr_directory)
    lines = [
        "## Benchmark comparison",
        "",
        "Regression threshold: 10% slower than the PR base. Benchmarks use BenchmarkDotNet ShortRun.",
        "",
        "| Benchmark | Base mean | PR mean | Change | Result |",
        "| --- | ---: | ---: | ---: | --- |",
    ]
    regressions = []
    compared = 0

    for report_name in sorted(base_reports.keys() & pr_reports.keys()):
        base_rows = {row_key(row): row for row in base_reports[report_name]}
        pr_rows = {row_key(row): row for row in pr_reports[report_name]}

        for key in sorted(base_rows.keys() & pr_rows.keys()):
            base_row = base_rows[key]
            pr_row = pr_rows[key]
            base_mean = mean_in_nanoseconds(base_row["Mean"])
            pr_mean = mean_in_nanoseconds(pr_row["Mean"])
            change = (pr_mean / base_mean) - 1 if base_mean else 0
            regressed = change > REGRESSION_THRESHOLD
            compared += 1

            benchmark = report_name.removesuffix("-report.csv") + " " + " ".join(
                value for value in key if value
            )
            result = "REGRESSION" if regressed else "OK"
            lines.append(
                f"| `{benchmark}` | {base_row['Mean']} | {pr_row['Mean']} | "
                f"{change:+.1%} | {result} |"
            )
            if regressed:
                regressions.append(f"{benchmark}: {change:+.1%}")

    if compared == 0:
        raise ValueError("No matching benchmark results were found in the base and PR reports.")

    if regressions:
        lines.extend(["", f"Detected {len(regressions)} performance regression(s):"])
        lines.extend(f"- {regression}" for regression in regressions)
    else:
        lines.extend(["", f"No regressions found across {compared} comparable benchmark(s)."])

    return lines, regressions


def main():
    if len(sys.argv) != 3:
        print("Usage: compare-benchmarks.py BASE_RESULTS_DIR PR_RESULTS_DIR", file=sys.stderr)
        return 2

    try:
        lines, regressions = compare_reports(sys.argv[1], sys.argv[2])
    except (OSError, ValueError, KeyError) as error:
        print(f"::error::Benchmark comparison failed: {error}")
        return 2

    report = "\n".join(lines)
    print(report)
    summary_path = os.environ.get("GITHUB_STEP_SUMMARY")
    if summary_path:
        with Path(summary_path).open("a", encoding="utf-8") as summary_file:
            summary_file.write(report + "\n")

    if regressions:
        print("::error::Benchmark results exceed the 10% regression threshold.")
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
