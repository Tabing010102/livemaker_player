# Synthetic fixtures

These 47 synthetic files (81,530 bytes in total, excluding this README) were
copied unchanged from [`GeMu404/livenyan`](https://github.com/GeMu404/livenyan),
`tests/fixtures/`, at commit
`7b898829e69c9ab5e03df41d65057b57085738d5` on 2026-11-14.

- License: **GPL-3.0-or-later**, as declared by livenyan. See the repository's
  root `LICENSE` for the GNU GPL version 3 text.
- Regeneration source: `ref/livenyan/tools/gen_fixtures.py` in the development
  workspace (upstream: `tools/gen_fixtures.py`). Run generators in a disposable
  copy of the reference project, then review and copy the resulting fixtures.
- Original directory structure and Japanese file names are preserved.
- These are generated test assets, not resources copied from a commercial game
  or an official LiveMaker package.
- The root `.gitattributes` marks binary formats, including `.exe`, `.lsb`,
  `.galx`, `.plain`, and `.rgba`, as binary to preserve their exact bytes.

The test project copies this directory to its output. In tests, use
`TestResources.FixturePath("ゲームメイン.lsb")` or
`TestResources.FixturePath("evt", "終了待ち.lsb")` rather than a path relative
to the current working directory.
