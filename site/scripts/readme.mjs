// Loads ScriptBeam's README.md for the site. Two readers use it: scripts/sync-content.mjs, which
// cuts the text into pages, and astro.config.mjs, which takes the site description from it.
import { readFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

export const readmePath = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..', '..', 'README.md');

// A passage wrapped in these two comments is meant for GitHub and nuget.org readers only (a link to
// this very site, say, or a contents list that duplicates the sidebar); the site drops it
const SKIP_START = '<!-- docs-site:skip-start -->';
const SKIP_END = '<!-- docs-site:skip-end -->';

/** The README with LF line endings and without the passages reserved for GitHub and nuget.org. */
export const readReadme = () =>
	readFileSync(readmePath, 'utf8')
		.replace(/\r\n/g, '\n')
		.replace(new RegExp(`${SKIP_START}[\\s\\S]*?${SKIP_END}\\n?`, 'g'), '');

// Lines placed between the title and the opening paragraph that are not prose: HTML comments, and
// rows made only of badges or images
const isDecoration = (line) =>
	/^\s*<!--.*-->\s*$/.test(line) || /^\s*((\[)?!\[[^\]]*\]\([^)]*\)(\]\([^)]*\))?\s*)+$/.test(line);

/**
 * The opening paragraph of the README (the first block of prose under the `#` title) as plain text,
 * with links reduced to their words and Markdown emphasis and backticks removed.
 */
export const readmeDescription = (source = readReadme()) => {
	const lines = source.split('\n');
	let i = lines.findIndex((line) => /^#\s+\S/.test(line));
	if (i < 0) throw new Error('README.md: a "#" title is needed before the description paragraph');
	i++;
	while (i < lines.length && (/^\s*$/.test(lines[i]) || isDecoration(lines[i]))) i++;
	const paragraph = [];
	for (; i < lines.length; i++) {
		const line = lines[i];
		if (/^\s*$/.test(line) || /^#{1,6}\s/.test(line) || /^ {0,3}(```|~~~)/.test(line)) break;
		paragraph.push(line.trim());
	}
	const text = paragraph
		.join(' ')
		.replace(/!\[[^\]]*\]\([^)]*\)/g, '')
		.replace(/\[([^\]]*)\]\([^)]*\)/g, '$1')
		.replace(/`/g, '')
		.replace(/(\*\*|__|\*|_)(\S(?:.*?\S)?)\1/g, '$2')
		.replace(/\s+/g, ' ')
		.trim();
	if (!text) throw new Error('README.md: the "#" title is not followed by a paragraph to describe the site with');
	return text;
};
