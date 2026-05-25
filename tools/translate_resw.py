#!/usr/bin/env python3
"""
translate_resw.py — AI-assisted translation for PigeonPost .resw files.

Usage:
    python tools/translate_resw.py [--mode all|new] [--lang de-DE,fr-FR,...]

Modes:
    all   Re-translate every key in every target language (improves existing strings).
    new   Only translate keys that are missing from the target language file.

Requirements:
    pip install openai

Environment:
    OPENAI_API_KEY  — OpenAI API key (set as GitHub Actions secret)
    OPENAI_MODEL    — Model to use (default: gpt-4o-mini)
"""

import argparse
import json
import os
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

try:
    from openai import OpenAI
except ImportError:
    sys.exit("ERROR: openai package not installed. Run: pip install openai")

# ── Configuration ─────────────────────────────────────────────────────────────

REPO_ROOT   = Path(__file__).parent.parent
STRINGS_DIR = REPO_ROOT / "Strings"
SOURCE_LANG = "en-US"

TARGET_LANGUAGES = {
    "de-DE": "German",
    "fr-FR": "French",
    "es-ES": "Spanish",
    "it-IT": "Italian",
    "zh-CN": "Simplified Chinese",
    "hi-IN": "Hindi",
}

APP_CONTEXT = """
PigeonPost is a Windows desktop application for sharing clipboard content and files
between PCs on a local network (LAN) or via Tailscale VPN. It runs as a small
always-on-top or tray icon app. UI strings are short labels, button text, tooltips,
status messages, and settings descriptions. Keep translations concise and natural
for a professional desktop application. Preserve any special characters like '&',
placeholders like {0} or {1}, newlines (\\n), and HTML entities exactly as-is.
""".strip()

BATCH_SIZE = 30  # keys per API call to stay well within token limits

# ── Resw helpers ──────────────────────────────────────────────────────────────

RESW_HEADER = """\
<?xml version="1.0" encoding="utf-8"?>
<root>
  <resheader name="resmimetype"><value>text/microsoft-resx</value></resheader>
  <resheader name="version"><value>2.0</value></resheader>
  <resheader name="reader"><value>System.Resources.ResXResourceReader, System.Windows.Forms, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089</value></resheader>
  <resheader name="writer"><value>System.Resources.ResXResourceWriter, System.Windows.Forms, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089</value></resheader>
"""


def read_resw(path: Path) -> dict[str, str]:
    """Returns {name: value} preserving insertion order."""
    if not path.exists():
        return {}
    tree = ET.parse(path)
    root = tree.getroot()
    result = {}
    for data in root.findall("data"):
        name = data.get("name", "")
        value_el = data.find("value")
        if name and value_el is not None:
            result[name] = value_el.text or ""
    return result


def read_resw_with_comments(path: Path) -> list[tuple[str | None, str, str]]:
    """
    Returns list of (comment_text | None, name, value).
    Comments are the XML comment nodes immediately before a <data> block
    (used as section markers like  <!-- ── MainWindow ── -->).
    """
    if not path.exists():
        return []
    content = path.read_text(encoding="utf-8")
    items: list[tuple[str | None, str, str]] = []
    import re
    # Match optional comment then data element
    pattern = re.compile(
        r'(?:(<!--.*?-->)\s*)?<data\s+name="([^"]+)"[^>]*>\s*<value>(.*?)</value>',
        re.DOTALL,
    )
    for m in pattern.finditer(content):
        comment = m.group(1)
        name    = m.group(2)
        value   = m.group(3)
        items.append((comment, name, value))
    return items


def write_resw(path: Path, source_items: list[tuple[str | None, str, str]], translations: dict[str, str]) -> None:
    """Writes a resw file preserving section comments from the source."""
    lines = [RESW_HEADER]
    for comment, name, _ in source_items:
        if comment:
            lines.append(f"\n  {comment}")
        translated = translations.get(name, "")
        # Escape XML special chars in value
        escaped = (translated
                   .replace("&", "&amp;")
                   .replace("<", "&lt;")
                   .replace(">", "&gt;"))
        lines.append(f'  <data name="{name}" xml:space="preserve"><value>{escaped}</value></data>')
    lines.append("</root>\n")
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text("\n".join(lines), encoding="utf-8")


# ── AI translation ────────────────────────────────────────────────────────────

def translate_batch(
    client: OpenAI,
    model: str,
    items: dict[str, str],
    target_lang: str,
    target_lang_name: str,
) -> dict[str, str]:
    """Translates a dict of {key: english_value} → {key: translated_value}."""
    payload = json.dumps(items, ensure_ascii=False)
    prompt = f"""\
You are a professional UI translator. Translate the following JSON object from English to {target_lang_name} ({target_lang}).

App context:
{APP_CONTEXT}

Rules:
- Return ONLY a valid JSON object with the exact same keys.
- Keep values concise — these are UI labels, button text, and tooltips.
- Preserve '&amp;', '{{0}}', '{{1}}', newlines and other special characters exactly.
- Do NOT translate the key names, only the values.
- Do NOT add explanations or markdown.

Input JSON:
{payload}
"""
    response = client.chat.completions.create(
        model=model,
        messages=[{"role": "user", "content": prompt}],
        temperature=0.2,
        response_format={"type": "json_object"},
    )
    raw = response.choices[0].message.content or "{}"
    try:
        return json.loads(raw)
    except json.JSONDecodeError as e:
        print(f"  WARNING: JSON parse error for batch: {e}")
        return {}


def translate_all(
    client: OpenAI,
    model: str,
    source_items: list[tuple[str | None, str, str]],
    existing: dict[str, str],
    target_lang: str,
    target_lang_name: str,
    mode: str,
) -> dict[str, str]:
    """
    Translates all (mode=all) or only missing (mode=new) keys.
    Returns merged dict of all translations.
    """
    # Decide which keys need translation
    if mode == "new":
        to_translate = {name: val for _, name, val in source_items if name not in existing}
    else:
        to_translate = {name: val for _, name, val in source_items}

    if not to_translate:
        print(f"  [{target_lang}] Nothing to translate.")
        return existing

    keys = list(to_translate.keys())
    translated: dict[str, str] = {}

    for i in range(0, len(keys), BATCH_SIZE):
        batch_keys = keys[i : i + BATCH_SIZE]
        batch = {k: to_translate[k] for k in batch_keys}
        print(f"  [{target_lang}] Translating keys {i+1}–{min(i+BATCH_SIZE, len(keys))} of {len(keys)}…")
        result = translate_batch(client, model, batch, target_lang, target_lang_name)
        translated.update(result)

    # Merge: start from existing, overwrite with newly translated
    merged = dict(existing)
    merged.update(translated)
    return merged


# ── Main ──────────────────────────────────────────────────────────────────────

def main() -> None:
    parser = argparse.ArgumentParser(description="Translate PigeonPost .resw files via OpenAI.")
    parser.add_argument("--mode", choices=["all", "new"], default="new",
                        help="'all' re-translates every key; 'new' only fills missing keys.")
    parser.add_argument("--lang", default="",
                        help="Comma-separated language tags to process (default: all target languages).")
    args = parser.parse_args()

    api_key = os.environ.get("OPENAI_API_KEY")
    if not api_key:
        sys.exit("ERROR: OPENAI_API_KEY environment variable is not set.")

    model = os.environ.get("OPENAI_MODEL", "gpt-4o-mini")
    client = OpenAI(api_key=api_key)

    # Determine which languages to process
    if args.lang:
        langs = {tag.strip(): TARGET_LANGUAGES[tag.strip()]
                 for tag in args.lang.split(",")
                 if tag.strip() in TARGET_LANGUAGES}
    else:
        langs = TARGET_LANGUAGES

    if not langs:
        sys.exit("ERROR: No valid target languages specified.")

    # Read source (en-US) with structure preserved
    source_path  = STRINGS_DIR / SOURCE_LANG / "Resources.resw"
    source_items = read_resw_with_comments(source_path)
    print(f"Source: {source_path} ({len(source_items)} keys, mode={args.mode}, model={model})")

    for tag, name in langs.items():
        target_path = STRINGS_DIR / tag / "Resources.resw"
        existing    = read_resw(target_path)
        print(f"\nProcessing {tag} ({name}) — {len(existing)} existing keys")

        merged = translate_all(client, model, source_items, existing, tag, name, args.mode)
        write_resw(target_path, source_items, merged)
        print(f"  → Written {len(merged)} keys to {target_path}")

    print("\nDone.")


if __name__ == "__main__":
    main()
