#!/usr/bin/env python3
"""Check documentation pages for the Markdown conventions that keep them rendering the same on github.com and the site."""

import argparse
from pathlib import Path
import re
import sys

FENCE = re.compile(r'^(\s*>?\s*)(`{3,}|~{3,})(.*)$')
LIST_ITEM = re.compile(r'^( *)([-*+]|\d+\.) +\S')
# a type name with generic arguments, such as IConsumer<T>, written as prose instead of inline code
GENERIC = re.compile(r'(?<![\w`])[A-Za-z_][\w.]*<[A-Za-z_][\w.?\[\]]*(?:\s*,\s*[A-Za-z_][\w.?\[\]]*)*>')
INLINE_CODE = re.compile(r'`+[^`]*`+')
SYMLINK_STUB = re.compile(r'^(?:\.\./)+\S+\.md$')


def check_page(text):
    """Return (line number, message) for each convention a page breaks."""
    if SYMLINK_STUB.fullmatch(text.strip()):
        return [(1, 'unexpanded symbolic link; clone with git config core.symlinks true')]
    problems, fence, previous = [], None, ''
    for number, line in enumerate(text.splitlines(), start=1):
        match = FENCE.match(line)
        if fence:
            if match and match.group(2)[0] == fence[0] and len(match.group(2)) >= len(fence) and not match.group(3).strip():
                fence = None
            continue
        if match:
            fence = match.group(2)
            if not match.group(3).strip():
                problems.append((number, 'code block without a language'))
            previous = line
            continue
        item = LIST_ITEM.match(line)
        if item:
            if len(item.group(1)) % 4:
                problems.append((number, 'nested list item not indented by a multiple of four spaces'))
            if previous.strip() and not LIST_ITEM.match(previous) and not previous.startswith((' ', '|', '>', '<', '#')):
                problems.append((number, 'list without a blank line before it'))
        prose = INLINE_CODE.sub('', line)
        if not prose.lstrip().startswith('<') and GENERIC.search(re.sub(r'\]\([^)]*\)', '](', prose)):
            problems.append((number, 'generic type outside inline code'))
        previous = line
    return problems


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('docs', type=Path, help='Folder of Markdown pages')
    args = parser.parse_args()
    failures = 0
    for page in sorted(args.docs.rglob('*.md')):
        for number, message in check_page(page.read_text(encoding='utf-8')):
            print(f'{page}:{number}: {message}')
            failures += 1
    print(f'{failures} problem(s) found' if failures else 'Documentation conventions: no problems found')
    return 1 if failures else 0


if __name__ == '__main__':
    sys.exit(main())
