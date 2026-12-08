// Writes the site's pages from the repository README, before every build.
//
// The README is ScriptBeam's documentation: it renders on GitHub and on nuget.org, and this script
// turns it into the site. The introduction and the HOME_SECTIONS make the home page; every other
// `##` section becomes a page under guide/. Each page gets its title as front matter, and every link
// from one section to another is pointed at the page and the heading id the site gives it. The pages
// are written to src/content/docs/, which is generated and git-ignored.
import { mkdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import GithubSlugger from 'github-slugger';
import { base } from '../site.mjs';

const siteDir = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const readmePath = path.resolve(siteDir, '..', 'README.md');
const docsDir = path.join(siteDir, 'src/content/docs');

// README text that the site leaves out (the link to the site itself, a table of contents that the
// sidebar already gives) is wrapped in these two comments
const SKIP_START = '<!-- docs-site:skip-start -->';
const SKIP_END = '<!-- docs-site:skip-end -->';
// `##` sections, in lower case, that join the introduction on the home page
const HOME_SECTIONS = new Set(['how it works', 'install']);
// Section title (lower case) -> file name of its page, when the slug of the title is too long
const PAGE_NAMES = new Map();

// The text of a heading as GitHub sees it when it computes the heading's anchor
const headingText = (raw) =>
	raw
		.replace(/!?\[([^\]]*)\]\([^)]*\)/g, '$1')
		.replace(/`/g, '')
		.replace(/\\(.)/g, '$1')
		.trim();

// Links between pages are absolute and include the base: starlight-links-validator ignores
// relative links, so only absolute ones get checked
const pageLink = (slug) => `${base}/${slug === '' ? '' : `${slug}/`}`;

const source = readFileSync(readmePath, 'utf8')
	.replace(/\r\n/g, '\n')
	.replace(new RegExp(`${SKIP_START}[\\s\\S]*?${SKIP_END}\\n?`, 'g'), '');

// 1. Sort the lines into code and prose, and find the headings of the prose. A fence ends only on a
//    line of the same character repeated at least as often as in the opening line, so a ```` fence
//    can contain a ``` one. `anchor` is the id GitHub gives the heading on the README page: the
//    README's links between sections use it.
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
if (fence) throw new Error('README.md: a fenced code block is never closed');

// 2. Cut the README into pages: everything before the first `##` plus the HOME_SECTIONS is the
//    home page, each other `##` section a guide page.
const firstSection = lines.findIndex((line) => line.heading?.level === 2);
if (firstSection < 0) throw new Error('README.md: no "##" section, so there is nothing to make pages from');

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

// 3. Compute the id each heading will have on its page. Starlight renders the page title itself,
//    so that heading leaves the body; on guide pages the remaining headings go up one level (### is
//    shown as ##). Ids are numbered per page when two headings share a text, so each page gets its
//    own slugger.
const anchors = new Map(); // README anchor -> { page, id }; id is null when it is the page title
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
		if (!target) throw new Error(`README.md: no heading has the anchor of the link "#${anchor}"`);
		if (target.page === page) return `](#${target.id ?? '_top'})`;
		return `](${pageLink(target.page.slug)}${target.id ? `#${target.id}` : ''})`;
	});

// Prose such as "returns a List<Order>" outside backticks would be parsed as an HTML tag and
// disappear from the page: say so during the build
const warnAboutHtmlLikeText = (text, page) => {
	const plain = text.replace(/`[^`]*`/g, '').replace(/\\[<>]/g, '');
	if (/<(?!https?:|mailto:|!--|br\s*\/?>)[A-Za-z/]/.test(plain)) {
		console.warn(`warning: "${page.title || 'home'}" has text that may be read as an HTML tag: ${text.trim().slice(0, 80)}`);
	}
};

// 4. Write the pages, starting from an empty folder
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

	// Trim blank lines at both ends, and a trailing --- rule: each section starts with its own title
	while (body.length && /^\s*$/.test(body[0])) body.shift();
	while (body.length && /^(---|\s*)$/.test(body[body.length - 1])) body.pop();

	if (page.home) {
		const escape = (value) => value.replace(/[<>]/g, (char) => `\\${char}`);
		body.push('', '## Documentation', '', ...guidePages.map((guide) => `- [${escape(guide.title)}](${pageLink(guide.slug)})`));
	}

	const frontMatter = ['---', `title: ${JSON.stringify(page.title)}`];
	if (!page.home) frontMatter.push('sidebar:', `  order: ${++order}`);
	frontMatter.push('---');

	const outFile = path.join(docsDir, page.home ? 'index.md' : `${page.slug}.md`);
	mkdirSync(path.dirname(outFile), { recursive: true });
	writeFileSync(outFile, `${frontMatter.join('\n')}\n\n${body.join('\n')}\n`);
}

console.log(`sync-content: ${pages.length} pages from README.md`);
