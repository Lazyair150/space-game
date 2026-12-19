#!/usr/bin/env python3
"""atb-demo governance gate.

Checks that project documents, ADRs, decision ledger, README links and the
frozen prototype baseline stay consistent. Run from anywhere:
    python atb-demo/scripts/check-governance.py
Exits 0 on success, 1 on any violation.
"""
from __future__ import annotations

import hashlib
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
DOCS = ROOT / "docs"
ADR_DIR = DOCS / "adr"
BASELINE = DOCS / "12-原型基线冻结登记.md"
LEDGER = DOCS / "09-决策台账.md"

ADS_STATUSES = {"待评审", "已接受", "已拒绝"}
ADR_STATUSES = ADS_STATUSES | {"已替代"}
errors: list[str] = []


def err(msg: str) -> None:
    errors.append(msg)


def read(path: Path) -> str:
    try:
        return path.read_text(encoding="utf-8")
    except OSError as exc:
        err(f"cannot read {path.relative_to(ROOT)}: {exc}")
        return ""


def sha256_file(path: Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as fh:
        for chunk in iter(lambda: fh.read(1 << 16), b""):
            h.update(chunk)
    return h.hexdigest()


def source_bundle_hash() -> str:
    exts = {".cs", ".csproj", ".html", ".css", ".js"}
    files = [
        p
        for base in ("src", "tests", "tools")
        for p in (ROOT / base).rglob("*")
        if p.is_file() and p.suffix in exts and "bin" not in p.parts and "obj" not in p.parts
    ]
    files.sort(key=lambda p: p.relative_to(ROOT).as_posix().lower())
    h = hashlib.sha256()
    for p in files:
        h.update(p.relative_to(ROOT).as_posix().encode())
        h.update(b"\0")
        h.update(p.read_bytes())
        h.update(b"\0")
    return h.hexdigest()


def check_readme_links() -> None:
    readme = DOCS / "README.md"
    text = read(readme)
    if not text:
        return
    linked_names: set[str] = set()
    for target in re.findall(r"\]\(([^)]+)\)", text):
        target = target.split("#", 1)[0].strip()
        if not target or "://" in target or target.startswith("mailto:"):
            continue
        resolved = (readme.parent / target).resolve()
        if not resolved.exists():
            err(f"README.md link target missing: {target}")
        if resolved.parent == DOCS.resolve() and resolved.suffix == ".md":
            linked_names.add(resolved.name)
    for md in sorted(DOCS.glob("*.md")):
        if md.name == "README.md":
            continue
        if md.name not in linked_names:
            err(f"docs/{md.name} is not indexed in docs/README.md")


def check_adrs() -> None:
    if not ADR_DIR.is_dir():
        err("docs/adr directory missing")
        return
    index_text = read(ADR_DIR / "README.md")
    template = ADR_DIR / "template.md"
    if not template.exists():
        err("docs/adr/template.md missing")
    adr_files = sorted(p for p in ADR_DIR.glob("ADR-*.md"))
    if not adr_files:
        err("no ADR files found")
    seen_ids: set[str] = set()
    for path in adr_files:
        m = re.match(r"ADR-(\d{4})-", path.name)
        if not m:
            err(f"ADR filename not in ADR-XXXX-*.md form: {path.name}")
            continue
        adr_id = f"ADR-{m.group(1)}"
        if adr_id in seen_ids:
            err(f"duplicate ADR id: {adr_id}")
        seen_ids.add(adr_id)
        text = read(path)
        status_match = re.search(r"^- 状态：(.+)$", text, flags=re.MULTILINE)
        if not status_match:
            err(f"{path.name}: missing '- 状态：...' line")
        else:
            status = status_match.group(1).strip()
            ok = any(status == s or status.startswith(s) for s in ADR_STATUSES)
            if not ok:
                err(f"{path.name}: invalid status '{status}'")
        for required in ("## 1.", "## 2.", "## 3.", "## 4.", "## 5.", "## 6."):
            if required not in text:
                err(f"{path.name}: missing section {required}")
        if path.name not in index_text and adr_id not in index_text:
            err(f"{path.name} is not listed in docs/adr/README.md")
    for found in re.findall(r"ADR-\d{4}", index_text):
        if found not in seen_ids:
            err(f"docs/adr/README.md references missing ADR: {found}")


def check_ledger() -> None:
    text = read(LEDGER)
    if not text:
        return
    for prefix, count in (("Q", 12), ("DG", 5), ("D", 11)):
        for n in range(1, count + 1):
            pattern = re.compile(rf"^\|\s*{prefix}{n}\s*\|", flags=re.MULTILINE)
            hits = pattern.findall(text)
            if not hits:
                err(f"09-决策台账.md missing row for {prefix}{n}")
            elif prefix in ("Q", "DG") and len(hits) != 1:
                err(f"09-决策台账.md expected exactly one primary row for {prefix}{n}, got {len(hits)}")
    for n in range(1, 7):
        if f"ADR-{n:04d}" not in text:
            err(f"09-决策台账.md missing ADR-{n:04d} reference")
    for marker in ("DG1", "DG2", "DG3", "DG4", "DG5"):
        if f"| {marker} |" not in text:
            err(f"09-决策台账.md missing decision gate row {marker}")


def check_doc_headers() -> None:
    required = ["00-文档与开发规范.md"] + [
        p.name
        for p in sorted(DOCS.glob("*.md"))
        if re.match(r"^(08|09|1[0-9]|2[0-9])-", p.name)
    ]
    for name in required:
        path = DOCS / name
        text = read(path)
        if not text:
            continue
        if "> 状态：" not in text and "> 状态：**" not in text:
            err(f"docs/{name}: missing '> 状态：' metadata line")
        if "> 性质：" not in text:
            err(f"docs/{name}: missing '> 性质：' metadata line")


def check_baseline() -> None:
    text = read(BASELINE)
    pack = ROOT / "content" / "base" / "pack.json"
    pack_hash = sha256_file(pack)
    if pack_hash not in text:
        err(f"12-原型基线冻结登记.md does not record current pack.json hash ({pack_hash})")
    bundle_hash = source_bundle_hash()
    if bundle_hash not in text:
        err(
            "12-原型基线冻结登记.md does not record current source bundle hash "
            f"({bundle_hash}); if prototype changed, record it explicitly first"
        )
    raw_names = [
        "桌面双人对战游戏规则说明书.docx",
        "武侠江湖-角色卡与武器卡表.docx",
        "双人对战ATB系统-架构设计文档.docx",
        "武侠对决-网页小游戏.html",
    ]
    for name in raw_names:
        path = ROOT / name
        if not path.exists():
            err(f"raw source material missing: {name}")
            continue
        digest = sha256_file(path)
        if digest not in text:
            err(f"raw source material changed or unrecorded hash: {name}")
    for fixed in ("AtbDuel.slnx", "run.bat"):
        path = ROOT / fixed
        digest = sha256_file(path)
        if digest not in text:
            err(f"12-原型基线冻结登记.md does not record current {fixed} hash ({digest})")


def check_required_docs() -> None:
    required = [
        "README.md",
        "00-文档与开发规范.md",
        "08-文档体系分析与构建进度设计.md",
        "09-决策台账.md",
        "10-信息分类与投影规范（草案）.md",
        "11-测试策略与验收矩阵.md",
        "12-原型基线冻结登记.md",
        "13-联机权威框架调研（初稿）.md",
        "14-R1.1骨架与自动化构建记录.md",
        "15-R1.2-R1.3内核时间轴与契约落地记录.md",
        "16-R1.3战斗结算默认语义补全记录.md",
        "17-R1.4通用行动与效果管线落地记录.md",
        "18-R1.5确定性回放与重建落地记录.md",
        "19-R1.6能力与模块注册表缺失态落地记录.md",
        "20-原型回归对照与差异清单.md",
        "21-R2角色域与模块机制落地记录.md",
        "22-R3订单行动与装配变化接入落地记录.md",
        "23-R4权威对战框架与投影落地记录.md",
        "24-R5内容配平规模化与候选发布记录.md",
        "25-候选发布说明（RC）.md",
        "26-V3运转逻辑与兼容专项记录.md",
        "27-项目评价与状态总结.md",
        "28-V3C第二轮与最小单机表现宿主记录.md",
        "29-ATB承载V3运行逻辑与行动内可回退意图任务档案.md",
    ]
    for name in required:
        if not (DOCS / name).exists():
            err(f"required document missing: docs/{name}")


def main() -> int:
    check_required_docs()
    check_readme_links()
    check_adrs()
    check_ledger()
    check_doc_headers()
    check_baseline()
    if errors:
        print(f"[governance] FAILED: {len(errors)} violation(s)")
        for item in errors:
            print(f"  - {item}")
        return 1
    print("[governance] OK: ADR/ledger/README/baseline checks passed")
    return 0


if __name__ == "__main__":
    sys.exit(main())
