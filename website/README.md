# MessageTransit documentation site

This folder holds the source of the MessageTransit documentation website. The pages are plain GitHub Markdown in `docs/`, so they also read correctly on github.com. The site is built with [Zensical](https://zensical.org).

The content is adapted and modified from the MassTransit documentation published with the MassTransit 8.x releases (commit `e8ecd6de9` in this repository's history), licensed under Apache-2.0. The site's About page describes the provenance.

## Layout

- `docs/` contains the pages. Each folder has a `.nav.yml` file that sets the order and titles in the navigation.
- `docs/migration/` contains symbolic links to the migration guides in the repository's top-level `docs/migration/` folder, which stays their only copy. Edit the guides there. On Windows, clone with `git config core.symlinks true` so the links work. The guides link to other repository files with GitHub URLs on `master`, which shows the released state, because relative links outside `docs/` do not resolve on the site; a file that exists only on `develop` cannot be linked until it is released.
- `docs/assets/` contains the images.
- `docs/stylesheets/extra.css` holds small style additions.
- `zensical.toml` is the site configuration.
- `requirements.txt` pins the build tools.

## Writing pages

Write [GitHub Flavored Markdown](https://github.github.com/gfm/) so a page reads the same on the site and on github.com:

- Use GitHub alerts for notes and warnings: `> [!NOTE]`, `> [!TIP]`, `> [!IMPORTANT]`, `> [!WARNING]`, `> [!CAUTION]`.
- Use `<details markdown>` with a `<summary>` for collapsible sections.
- Link to other pages and images with relative paths that include the `.md` extension, for example `[consumers](../concepts/consumers.md)`. The build checks every link and anchor.
- Indent nested lists by four spaces, and leave a blank line before a list.
- Put type names with generics, such as `IConsumer<T>`, in backticks.
- Name the language of every code block, for example `csharp`, `json` or `text`.

From the repository root, `python3 scripts/check_docs.py website/docs` checks the list, generic type and code block conventions.

## Build the site

Python 3.11 or later is required.

```bash
python3 -m venv .venv
.venv/bin/python -m pip install -r requirements.txt
.venv/bin/zensical build --strict
```

The site is written to `site/`. `--strict` stops the build when a link or an anchor does not resolve.

## Preview the site

```bash
.venv/bin/zensical serve
```

The preview runs at `http://localhost:8000/MessageTransit/` and reloads as you edit.

## Publishing

The [documentation workflow](../.github/workflows/docs.yml) runs the convention check and the strict build on every pull request that changes the site. Pushes to `master` also deploy the site to GitHub Pages at <https://jacobchwastek.github.io/MessageTransit/>.
