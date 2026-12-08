# ScriptBeam documentation site

This folder is the ScriptBeam documentation site, built with [Starlight](https://starlight.astro.build) and published
on GitHub Pages at <https://ngwes.github.io/ScriptBeam/>.

## Where the content comes from

Nothing in this folder is documentation. The repository's `README.md` is the documentation, the same text that GitHub
and nuget.org show, and `scripts/sync-content.mjs` turns it into the site's pages before every `dev` and `build`:

- the introduction (the text before the first `##`) and the sections named in `HOME_SECTIONS` ("How it works" and
  "Install") make the home page, which ends with a list of the other pages;
- every other `##` section becomes a page under `guide/`, in README order, named after the slug of its title unless
  `PAGE_NAMES` gives it a shorter name;
- each page's title becomes its front matter, and its deeper headings move up one level;
- a link from one section to another (`[text](#anchor)`) is rewritten to the page and heading id that the site gives
  that heading. A link to an anchor that no heading has stops the sync with an error.

The pages are written to `src/content/docs/`, which is git-ignored. To change the documentation, edit the README;
`HOME_SECTIONS` and `PAGE_NAMES` at the top of the sync script are the only settings.

### Markers

Text that belongs on GitHub and nuget.org but not on the site (a link to this site, a table of contents that the
sidebar already provides) goes between two comments, and the sync leaves it out:

```markdown
<!-- docs-site:skip-start -->
Read the documentation at https://ngwes.github.io/ScriptBeam/
<!-- docs-site:skip-end -->
```

The `<!-- script: NAME -->` and `<!-- example: NAME -->` comments that precede the README's code blocks are kept as
they are: they are HTML comments, invisible on the site.

## Commands

Run from this folder, with a Node version that Astro supports (22.23.4 or later):

| Command                  | What it does                                                               |
| :----------------------- | :------------------------------------------------------------------------- |
| `npm ci`                 | Install the exact dependencies of `package-lock.json`                      |
| `npm run dev`            | Sync the content, then serve the site at `http://localhost:4321/ScriptBeam/` |
| `npm run sync`           | Sync the content again after editing the README while `dev` runs           |
| `npm run build`          | Sync the content, build the site into `dist/` and check its links          |
| `npm run preview`        | Serve the built `dist/` folder                                             |
| `npm run check:contrast` | Check that the theme's text colours reach WCAG AA (4.5:1) in both themes   |

`npm run build` fails when a link points to a page or a heading that does not exist
([starlight-links-validator](https://github.com/HiDeoo/starlight-links-validator)). The validator checks only absolute
links, so the sync script writes every link between pages with the base path `/ScriptBeam` (defined in `site.mjs`).

The site has its own `package.json`; the .NET solution does not depend on it.

## Theme

The look is a beam of light in the dark: a deep night-blue ground, one luminous cyan for structure, links and the
current page, and a warm amber kept for the few things that call for attention. The dark theme is the default; a light
theme keeps the same roles on a cool paper white, and the theme switch in the header picks between them.

- `src/styles/scriptbeam.css` sets Starlight's colour and font variables for both themes, and adds the details: the
  thin luminous rule under the header, the lit entry of the current page in the sidebar, the short beam under each
  `##` heading, a faint diagonal beam across the page, and a soft cyan halo around the keyboard focus.
- `src/code-themes.mjs` and `ec.config.mjs` theme the code blocks (Expressive Code) to match, in both themes.
- `src/assets/scriptbeam-mark.svg` (the header logo) and `public/favicon.svg` are the ScriptBeam mark, a diagonal beam
  from an amber source, drawn by hand in SVG.
- `npm run check:contrast` reads the stylesheet and checks the main text and background pairs of both themes. The
  colours it reads are plain hex values for that reason. It is run by hand after a colour change, not by the build.

### Fonts

Both fonts are self-hosted from npm packages; the site makes no request to a font service.

- [Plus Jakarta Sans](https://github.com/tokotype/PlusJakartaSans), a geometric sans, for headings and text:
  [@fontsource/plus-jakarta-sans](https://www.npmjs.com/package/@fontsource/plus-jakarta-sans), © The Plus Jakarta
  Sans Project Authors.
- [JetBrains Mono](https://github.com/JetBrains/JetBrainsMono) for code:
  [@fontsource/jetbrains-mono](https://www.npmjs.com/package/@fontsource/jetbrains-mono), © The JetBrains Mono Project
  Authors.

Both are licensed under the SIL Open Font License 1.1. Their license texts are in `public/fonts/` and are published
with the site.

## Deployment

`.github/workflows/deploy-docs.yml` builds the site on every pull request into `main` that touches the README, this
folder or the workflow, and deploys it on every such push to `main`. Two settings are needed once on the repository
before it deploys:

1. **Settings → Pages → Source: GitHub Actions**.
2. The repository variable `DEPLOY_DOCS` set to `true` (**Settings → Secrets and variables → Actions → Variables**).

Until both are in place, the build still runs and the deploy job is skipped.
