# ScriptBeam documentation site

Everything published on <https://ngwes.github.io/ScriptBeam/> is generated from this folder by
[Starlight](https://starlight.astro.build), an Astro documentation theme.

## Where the words come from

You will not find documentation text in this folder. ScriptBeam documents itself in the repository's `README.md`, the
page readers already see on GitHub and nuget.org, and `scripts/sync-content.mjs` derives the site from it each time
`npm run dev` or `npm run build` starts:

- the start page gathers the opening of the README (everything above the first `##`) together with the sections listed
  in `HOME_SECTIONS`, currently "How it works" and "Install", and closes with links to the guide;
- each remaining `##` section is published as its own page under `guide/`, in the order the README gives, with the
  slug of its title as file name (or the shorter name `PAGE_NAMES` assigns it);
- a section's title moves into the page's front matter and its subheadings rise by one level;
- an in-README jump such as `[text](#caching)` is retargeted to the page now holding that heading, and to the id the
  heading carries there. A jump to an anchor that matches no heading aborts the generation with an error;
- a not-found page is added, pointing back to the overview.

The site's description (the text search engines and link previews show) is the README's opening paragraph, read at
build time by `scripts/readme.mjs`, the module that loads the README for both the generator and `astro.config.mjs`.

The output goes to `src/content/docs/`, which git ignores and the generator empties on each run. Documentation fixes
therefore belong in `README.md`; the generator's only settings are `HOME_SECTIONS` and `PAGE_NAMES`, declared near the
top of `scripts/sync-content.mjs`.

### Markers

A passage meant for GitHub and nuget.org readers alone (a pointer to these pages, a contents list the sidebar would repeat)
is fenced by two HTML comments, and the generator drops it:

```markdown
<!-- docs-site:skip-start -->
Read the documentation at https://ngwes.github.io/ScriptBeam/
<!-- docs-site:skip-end -->
```

The `<!-- script: NAME -->` and `<!-- example: NAME -->` comments placed above the README's code blocks reach the
site unchanged; browsers do not display HTML comments.

## Commands

Open a terminal in `site/`. Astro needs Node 22.23.4 or newer.

| Command                  | Effect                                                                         |
| :----------------------- | :----------------------------------------------------------------------------- |
| `npm ci`                 | Installs the packages pinned in `package-lock.json`                            |
| `npm run dev`            | Regenerates the pages, then starts a live server on `http://localhost:4321/ScriptBeam/` |
| `npm run sync`           | Regenerates the pages only, e.g. after a README edit while the live server runs |
| `npm run build`          | Regenerates the pages and writes the static site to `dist/`, validating its links |
| `npm run preview`        | Serves whatever `dist/` currently holds                                        |
| `npm run check:contrast` | Measures the theme's main text colours against WCAG AA (4.5:1), dark and light |

Internal links are validated during `npm run build` by
[starlight-links-validator](https://github.com/HiDeoo/starlight-links-validator): one that names a missing page or
heading makes the build exit with an error. That plugin only examines URLs that begin with the site's base path, which
is why the generator spells out `/ScriptBeam/...` (the value exported by `site.mjs`) in every link it rewrites.

Nothing in the .NET solution refers to this folder, and its npm packages are declared separately, in
`site/package.json`.

## Theme

ScriptBeam's look is a beam of light in the dark. Night blue is the ground; a single luminous cyan marks structure,
links and the page being read; amber appears only where something asks for attention. Night is the default theme,
paper the alternative: the same colour roles on a cool white, chosen with the switch in the top bar.

- `src/styles/scriptbeam.css` fills in the colour and typeface custom properties that Starlight exposes, for both themes, and adds ScriptBeam's
  touches: a hairline of light along the bottom of the top bar, a cyan edge and fading wash on the current sidebar
  entry, a short lit segment under every `##` heading, a barely visible diagonal shaft of light behind the page, and a
  soft glow around whatever has keyboard focus. Its own custom properties share the `--beam-` prefix.
- `src/code-themes.mjs` holds the token colours of the code blocks for both themes; `ec.config.mjs` fits the code
  frames to the rest of the page.
- `src/assets/scriptbeam-mark.svg` is the logo in the top bar and `public/favicon.svg` the browser tab icon: the same
  hand-drawn SVG of a cyan beam fanning out from an amber point, on a night-blue tile with a faint cyan rim.
- `npm run check:contrast` parses the stylesheet and measures the main text-on-background pairs of each theme. To keep
  that parsing simple, the colours it reads are written as plain hex values. Nothing runs it automatically; run it
  after changing a colour.

### Fonts

The browser downloads the fonts from this site itself, not from a third-party font host; the font files come from
`@fontsource` packages on npm.

- [Plus Jakarta Sans](https://github.com/tokotype/PlusJakartaSans), a geometric sans serif, sets the headings and the
  prose. Package: [@fontsource/plus-jakarta-sans](https://www.npmjs.com/package/@fontsource/plus-jakarta-sans).
  Copyright The Plus Jakarta Sans Project Authors.
- [JetBrains Mono](https://github.com/JetBrains/JetBrainsMono) sets the code. Package:
  [@fontsource/jetbrains-mono](https://www.npmjs.com/package/@fontsource/jetbrains-mono). Copyright The JetBrains Mono
  Project Authors.

Both typefaces are licensed with the SIL Open Font License, version 1.1. The full license of each one ships alongside the
site, as `fonts/Plus-Jakarta-Sans-OFL.txt` and `fonts/JetBrains-Mono-OFL.txt` (sources in `public/fonts/`).

## Deployment

The workflow `.github/workflows/deploy-docs.yml` reacts to changes to `README.md`, to `site/` or to itself. For a
pull request into `main` it only builds the site, as a check. After a merge into `main` it builds the site and then
publishes it, provided the repository has been prepared once:

1. **Settings → Pages → Source: GitHub Actions**;
2. a repository variable named `DEPLOY_DOCS` with the value `true` (**Settings → Secrets and variables → Actions →
   Variables**).

Without the variable, the publishing job is skipped and only the build runs.
