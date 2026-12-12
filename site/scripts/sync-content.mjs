// Generates the Markdown pages of the site out of README.md; `npm run dev` and `npm run build` run
// it first.
//
// ScriptBeam keeps one text for its documentation, the README, shown as is on GitHub and on
// nuget.org. Here that text is split: the opening and the HOME_SECTIONS form the start page, and
// each remaining `##` section is published on its own under guide/. Every page receives front
// matter with its title, and every `[text](#anchor)` jump between sections is retargeted to the
// page where that section now lives. The output folder, src/content/docs/, is rebuilt from scratch
// on each run and is not committed.
import { mkdirSync, rmSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import GithubSlugger from 'github-slugger';
import { base } from '../site.mjs';
import { readReadme } from './readme.mjs';

const siteDir = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const docsDir = path.join(siteDir, 'src/content/docs');

// `##` titles, lower-cased, whose sections stay on the start page rather than getting separate pages
const HOME_SECTIONS = new Set(['how it works', 'install']);
// Lower-cased `##` title -> file name to use for its page, for titles whose slug would be unwieldy
const PAGE_NAMES = new Map([['writing scripts as c# classes', 'script-classes']]);

// Strips a heading down to the words GitHub derives its anchor from: link targets, backticks and
// backslash escapes do not count
const headingText = (raw) =>
	raw
		.replace(/!?\[([^\]]*)\]\([^)]*\)/g, '$1')
		.replace(/`/g, '')
		.replace(/\\(.)/g, '$1')
		.trim();

// Every page-to-page link is written as a root-relative URL that starts with the base path:
// starlight-links-validator inspects those and passes over relative ones
const pageLink = (slug) => `${base}/${slug === '' ? '' : `${slug}/`}`;

const source = readReadme();

// Step 1. Walk the README line by line, telling code apart from prose and noting each heading.
// Code fences nest by length: a fence made of four backticks stays open across a line of three,
// and it ends at a later run of that very character, no shorter than the opener. `anchor` is the
// fragment GitHub assigns the heading on the README page; README links written `#...` refer to it.
const readmeSlugger = new GithubSlugger();
let fence = null;
const lines = source.split('\n').map((text) => {
	if (fence) {
		const close = text.match(/^ {0,3}(`{3,}|~{3,})\s*$/);
		if (close && close[1][0] === fence[0] && close[1].length >= fence.length) fence = null;
		return { text, fence: true };
	}
	const open = text.match(/^ {0,3}(`{3,}|~{3,})/);
	if (open) {
		fence = open[1];
		return { text, fence: true };
	}
	const match = text.match(/^(#{1,6})\s+(.+?)\s*$/);
	if (!match) return { text, fence: false };
	const title = headingText(match[2]);
	return { text, fence: false, heading: { level: match[1].length, raw: match[2], title, anchor: readmeSlugger.slug(title) } };
});
if (fence) throw new Error(`README.md: the code fence ${fence} reaches the end of the file without its closing line`);

// Step 2. Assign the lines to pages. The start page takes what precedes the first `##` and every
// section listed in HOME_SECTIONS; each other `##` opens a guide page.
const firstSection = lines.findIndex((line) => line.heading?.level === 2);
if (firstSection < 0) throw new Error('README.md: the site is cut along "##" headings and the README contains none');

const fileSlugger = new GithubSlugger();
const home = { slug: '', title: '', home: true, lines: lines.slice(0, firstSection) };
const pages = [home];
let current = home;
for (const line of lines.slice(firstSection)) {
	if (line.heading?.level === 2) {
		const title = line.heading.title;
		if (HOME_SECTIONS.has(title.toLowerCase())) {
			current = home;
		} else {
			const file = fileSlugger.slug(PAGE_NAMES.get(title.toLowerCase()) ?? title);
			current = { slug: `guide/${file}`, title, home: false, lines: [] };
			pages.push(current);
		}
	}
	current.lines.push(line);
}

// Step 3. Predict the fragment of every heading on the page that will show it. The heading that
// names a page moves into its front matter (Starlight prints the title above the body), and a guide
// page shifts its other headings up a level, so a README ### becomes a ## there. Starlight suffixes
// repeated heading ids within one page only, hence a fresh slugger for each page.
const anchors = new Map(); // README fragment -> { page, id }, with id null for the heading that titles the page
for (const page of pages) {
	const slugger = new GithubSlugger();
	let titleSeen = false;
	for (const line of page.lines) {
		const heading = line.heading;
		if (!heading) continue;
		const isTitle = page.home ? heading.level === 1 && !titleSeen : heading.level === 2 && !titleSeen;
		if (isTitle) {
			titleSeen = true;
			if (page.home) page.title = heading.title;
			line.drop = true;
			anchors.set(heading.anchor, { page, id: null });
			continue;
		}
		heading.shownLevel = page.home ? heading.level : heading.level - 1;
		heading.id = slugger.slug(heading.title);
		anchors.set(heading.anchor, { page, id: heading.id });
	}
}

const rewriteLinks = (text, page) =>
	text.replace(/\]\(#([^)\s]+)\)/g, (_match, anchor) => {
		const target = anchors.get(anchor);
		if (!target) throw new Error(`README.md: "#${anchor}" points to an anchor that none of the headings produces`);
		if (target.page === page) return `](#${target.id ?? '_top'})`;
		return `](${pageLink(target.page.slug)}${target.id ? `#${target.id}` : ''})`;
	});

// In running text, a C# generic such as Task<Order> written without backticks is taken for an
// element by the Markdown renderer and vanishes from the output; flag such lines in the build log
const warnAboutHtmlLikeText = (text, page) => {
	const plain = text.replace(/`[^`]*`/g, '').replace(/\\[<>]/g, '');
	if (/<(?!https?:|mailto:|!--|br\s*\/?>)[A-Za-z/]/.test(plain)) {
		console.warn(`sync-content: possible HTML tag in prose on page "${page.title || 'home'}": ${text.trim().slice(0, 80)}`);
	}
};

// Step 4. Empty the output folder and write every page into it.
rmSync(docsDir, { recursive: true, force: true });

const guidePages = pages.filter((page) => !page.home);
let order = 0;
for (const page of pages) {
	const body = page.lines
		.filter((line) => !line.drop)
		.map((line) => {
			if (line.fence) return line.text;
			if (line.heading) return `${'#'.repeat(line.heading.shownLevel)} ${line.heading.raw}`;
			warnAboutHtmlLikeText(line.text, page);
			return rewriteLinks(line.text, page);
		});

	// A page should open on its first real line and stop at its last one: drop empty lines at either
	// end, and a closing --- that only separated this section from the next in the README
	while (body.length && /^\s*$/.test(body[0])) body.shift();
	while (body.length && /^(---|\s*)$/.test(body[body.length - 1])) body.pop();

	if (page.home) {
		const escape = (value) => value.replace(/[<>]/g, (char) => `\\${char}`);
		body.push('', '## Guide', '', ...guidePages.map((guide) => `- [${escape(guide.title)}](${pageLink(guide.slug)})`));
	}

	const frontMatter = ['---', `title: ${JSON.stringify(page.title)}`];
	if (!page.home) frontMatter.push('sidebar:', `  order: ${++order}`);
	frontMatter.push('---');

	const outFile = path.join(docsDir, page.home ? 'index.md' : `${page.slug}.md`);
	mkdirSync(path.dirname(outFile), { recursive: true });
	writeFileSync(outFile, `${frontMatter.join('\n')}\n\n${body.join('\n')}\n`);
}

// The page served for an address that matches nothing. The README has no such section, so the
// generator supplies one, with a way back to the start page and to the first guide page.
const notFound = [
	'---',
	'title: "Nothing at this address"',
	'template: splash',
	'editUrl: false',
	'pagefind: false',
	'---',
	'',
	'This address does not lead to a page of the ScriptBeam documentation. It may have moved when the README was reorganised.',
	'',
	`- [Back to the overview](${pageLink('')})`,
	...(guidePages.length ? [`- [Open the guide at ${guidePages[0].title.replace(/[<>]/g, (char) => `\\${char}`)}](${pageLink(guidePages[0].slug)})`] : []),
];
writeFileSync(path.join(docsDir, '404.md'), `${notFound.join('\n')}\n`);

console.log(`sync-content: ${pages.length} pages from README.md`);
