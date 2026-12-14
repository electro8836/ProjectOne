# -*- coding: utf-8 -*-
"""다국어 문구(Shared/XLS/Localization.xlsx) 점검 도구. 규칙은 Shared/Design/다국어_설계.md.

사용법:
	python localization.py check             옮기지 않은 한글 · 없는 ID · 쓰지 않는 ID · 빠진 번역을 찾는다
	python localization.py check --missing   빠진 번역을 한 줄씩 모두 출력한다
"""

import argparse
import re
import sys
from pathlib import Path

import openpyxl

sys.stdout.reconfigure(encoding="utf-8")

ROOT = Path(__file__).resolve().parents[3]
XLS_DIR = ROOT / "Shared" / "XLS"
LOCALIZATION_FILE = XLS_DIR / "Localization.xlsx"
PROJECT_DIR = ROOT / "ProjectOne" / "Assets" / "Project"

LANGUAGES = ("Ja", "En")	# 한국어(Ko)는 원문이라 번역 대상이 아니다
FIRST_ROW = 4

# 유저에게 보이지 않아 한국어를 그대로 적는 칸
SKIP_SHEETS = ("#BanWord", "#BadWord_KR", "#BadWord_US", "#BadWord_JP")
SKIP_FIELDS = ("Dungeon.Desc", "EquipGradeWeight.Desc", "SkillParamDef.Desc")
SKIP_CODE = ("QuestCatalog.cs", "RewardRoller.cs")	# 데이터 검증·로그용 문구만 있는 파일

HANGUL = re.compile("[가-힣]")
PLACEHOLDER = re.compile(r"\{\d+")
CS_TOKEN = re.compile(r'//[^\n]*|/\*.*?\*/|\$?@"(?:[^"]|"")*"|\$?"(?:\\.|[^"\\\n])*"|\'(?:\\.|[^\'\\])\'', re.S)
CS_LOG = re.compile(r"Debug\.Log|LogError|LogWarning|Exception\(|\[(Tooltip|Header|ContextMenu|MenuItem|CreateAssetMenu)")
CS_KEY = re.compile(r"\bLocalization\.([A-Z]\w*)")
CS_IGNORE = "번역 제외"	# 줄 끝 주석에 적으면 검사에서 뺀다 (개발자용 문구·글자 계산 등)


def text(value):
	return "" if value is None else str(value)


def readLocalization():
	sheet = openpyxl.load_workbook(LOCALIZATION_FILE, data_only=True, read_only=True)["#Localization"]
	rows = list(sheet.iter_rows(values_only=True))
	columns = {text(name).lstrip("!"): index for index, name in enumerate(rows[1]) if name is not None}
	result = []
	for row in rows[FIRST_ROW - 1:]:
		if text(row[columns["ID"]]) == "":
			continue
		entry = {"key": text(row[columns["ID"]]), "Ko": text(row[columns["Ko"]])}
		for language in LANGUAGES:
			entry[language] = text(row[columns[language]])
		result.append(entry)
	return result


# 다른 테이블의 !Localization 칸은 쓰는 ID 로 모으고, !string 칸에 한글이 남아 있으면 문제로 올린다.
def scanTables(used, problems):
	for path in sorted(XLS_DIR.glob("*.xlsx")):
		if path.name.startswith("~$") or path == LOCALIZATION_FILE:
			continue
		for sheet in openpyxl.load_workbook(path, data_only=True, read_only=True):
			if sheet.title.startswith("#") == False or sheet.title in SKIP_SHEETS:
				continue
			rows = list(sheet.iter_rows(values_only=True))
			if len(rows) < FIRST_ROW or rows[0][0] not in ("!Table", "!EnumTable"):
				continue
			for column, name in enumerate(rows[1]):
				field = f"{rows[0][1]}.{name}"
				for row in rows[FIRST_ROW - 1:]:
					value = text(row[column])
					if text(row[1]) == "" or value == "":
						continue
					if rows[2][column] == "!Localization":
						used.setdefault(value, f"{field} {row[1]}")
					elif rows[2][column] == "!string" and field not in SKIP_FIELDS and HANGUL.search(value):
						problems.append(f"{field} {row[1]}  Localization ID 가 아닌 한글  {value}")


def scanUxml(used, problems):
	for path in sorted((PROJECT_DIR / "UIToolkit").rglob("*.uxml")):
		source = path.read_text(encoding="utf-8-sig")
		for match in re.finditer(r'([\w-]+)="([^"]*)"', source):
			line = source.count("\n", 0, match.start()) + 1
			if HANGUL.search(match.group(2)):
				problems.append(f"{path.name}:{line}  옮기지 않은 한글  {match.group(2)}")
			elif match.group(1) == "text" and match.group(2).startswith("#"):
				used.setdefault(match.group(2)[1:], f"{path.name}:{line}")


def scanCode(used, problems):
	scripts = PROJECT_DIR / "Scripts"
	for path in sorted(scripts.rglob("*.cs")):
		parts = path.relative_to(scripts).parts
		if "Editor" in parts or "Dev" in parts or "ExcelData" in parts or path.name in SKIP_CODE:
			continue
		source = path.read_text(encoding="utf-8-sig")
		for match in CS_TOKEN.finditer(source):
			token = match.group()
			if token.startswith(("//", "/*")) or HANGUL.search(token) is None:
				continue
			lineEnd = source.find("\n", match.end())
			if CS_IGNORE in source[match.end():lineEnd]:
				continue
			# 로그·예외·인스펙터 문구는 번역하지 않는다 — 같은 문장 안에 있는지 본다
			start = max(source.rfind(";", 0, match.start()), source.rfind("{\n", 0, match.start()), source.rfind("}\n", 0, match.start()))
			if CS_LOG.search(source[start + 1:match.start()]):
				continue
			line = source.count("\n", 0, match.start()) + 1
			problems.append(f"{path.name}:{line}  옮기지 않은 한글  {token}")
		for match in CS_KEY.finditer(source):
			if match.group(1) != "None":
				used.setdefault(match.group(1), f"{path.name}:{source.count(chr(10), 0, match.start()) + 1}")


def check(showMissing):
	entries = readLocalization()
	problems = []
	used = {}
	scanTables(used, problems)
	scanUxml(used, problems)
	scanCode(used, problems)

	keys = set()
	for entry in entries:
		if entry["key"] in keys:
			problems.append(f"ID 중복  {entry['key']}")
		keys.add(entry["key"])
		if entry["Ko"] == "":
			problems.append(f"한국어 없음  {entry['key']}")

		# 자리표시자({0})가 다르면 실행 중에 값이 빠지거나 예외가 난다
		expected = sorted(set(PLACEHOLDER.findall(entry["Ko"])))
		for language in LANGUAGES:
			if entry[language] != "" and sorted(set(PLACEHOLDER.findall(entry[language]))) != expected:
				problems.append(f"{entry['key']}  {language} 의 {{0}} 자리표시자가 한국어와 다름")

	for key in used:
		if key not in keys:
			problems.append(f"{used[key]}  Localization 에 없는 ID  {key}")

	print(f"[문제] {len(problems)}건")
	for problem in problems:
		print("  " + problem)

	unused = [key for key in sorted(keys) if key not in used]
	print(f"[쓰지 않는 ID] {len(unused)}개")
	for key in unused:
		print("  " + key)

	print(f"[문구] {len(entries)}개")
	for language in LANGUAGES:
		missing = [entry for entry in entries if entry[language] == ""]
		print(f"  {language} 없음 {len(missing)}개")
		if showMissing:
			for entry in missing:
				print(f"    {entry['key']}: {entry['Ko']!r}")

	return 1 if len(problems) > 0 else 0


def main():
	parser = argparse.ArgumentParser(description="다국어 문구 점검")
	parser.add_argument("command", choices=("check",))
	parser.add_argument("--missing", action="store_true", help="빠진 번역을 한 줄씩 출력")
	return check(parser.parse_args().missing)


if __name__ == "__main__":
	sys.exit(main())
