// Checks that the text colours of the ScriptBeam theme reach WCAG AA (4.5:1) in both themes.
//
// Reads src/styles/scriptbeam.css, collects the custom properties of the top-level `:root` rules
// (the dark theme, the default) and of the `:root[data-theme='light']` rules (the light theme, on
// top of the dark values, as the cascade applies them), then prints the contrast ratio of every
// pair below. Exits with code 1 when a ratio is under 4.5 or a colour is missing.
//
// The properties read here are written as plain hex values in the stylesheet, so no CSS has to be
// evaluated. Run by hand with `npm run check:contrast`; the build does not run it.
import { readFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const siteDir = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const cssPath = path.join(siteDir, 'src/styles/scriptbeam.css');

const MINIMUM = 4.5;
// [text, background]
const PAIRS = [
	['--sl-color-text', '--sl-color-bg'],
	['--sl-color-text', '--sl-color-bg-sidebar'],
	['--sl-color-text-accent', '--sl-color-bg'],
	['--sl-color-white', '--sl-color-bg-nav'],
	['--sl-color-gray-3', '--sl-color-bg'],
	['--sl-color-text-invert', '--sl-color-bg-accent'],
	['--sl-color-text', '--sl-color-bg-inline-code'],
];

const DARK = ':root';
const LIGHT = ":root[data-theme='light']";

// The rules at the top level of the stylesheet (those inside @media and the like are skipped),
// as { selectors, body }
const topLevelRules = (css) => {
	const rules = [];
	let depth = 0;
	let start = 0;
	let selector = '';
	for (let i = 0; i < css.length; i++) {
		if (css[i] === '{') {
			if (depth === 0) {
				selector = css.slice(start, i);
				start = i + 1;
			}
			depth++;
		} else if (css[i] === '}') {
			depth--;
			if (depth === 0) {
				const selectors = selector.split(',').map((s) => s.trim().replace(/"/g, "'"));
				rules.push({ selectors, body: css.slice(start, i) });
				start = i + 1;
			}
		} else if (css[i] === ';' && depth === 0) {
			start = i + 1; // an at-rule without a block, such as @import
		}
	}
	return rules;
};

const declarations = (body) => {
	const values = new Map();
	for (const match of body.matchAll(/(--[\w-]+)\s*:\s*([^;]+);?/g)) values.set(match[1], match[2].trim());
	return values;
};

const luminance = (hex) => {
	const channels = [1, 3, 5].map((i) => parseInt(hex.slice(i, i + 2), 16) / 255);
	const [r, g, b] = channels.map((c) => (c <= 0.04045 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4));
	return 0.2126 * r + 0.7152 * g + 0.0722 * b;
};

const ratio = (a, b) => {
	const [light, dark] = [luminance(a), luminance(b)].sort((x, y) => y - x);
	return (light + 0.05) / (dark + 0.05);
};

// #abc and #aabbcc; anything else (a var(), a name, an alpha channel) is refused
const normalise = (value) => {
	const short = value.match(/^#([0-9a-f])([0-9a-f])([0-9a-f])$/i);
	if (short) return `#${short[1]}${short[1]}${short[2]}${short[2]}${short[3]}${short[3]}`.toLowerCase();
	return /^#[0-9a-f]{6}$/i.test(value) ? value.toLowerCase() : null;
};

let css;
try {
	css = readFileSync(cssPath, 'utf8');
} catch (error) {
	console.error(`check-contrast: cannot read ${path.relative(siteDir, cssPath)} (${error.code ?? error.message})`);
	process.exit(1);
}
css = css.replace(/\/\*[\s\S]*?\*\//g, '');

const rules = topLevelRules(css);
const collect = (selector, into) => {
	for (const rule of rules) {
		if (rule.selectors.includes(selector)) for (const [name, value] of declarations(rule.body)) into.set(name, value);
	}
	return into;
};
const dark = collect(DARK, new Map());
const light = collect(LIGHT, new Map(dark));

let failures = 0;
for (const [theme, values] of [
	['dark', dark],
	['light', light],
]) {
	console.log(`${theme} theme`);
	for (const [text, background] of PAIRS) {
		const fg = normalise(values.get(text) ?? '');
		const bg = normalise(values.get(background) ?? '');
		if (!fg || !bg) {
			failures++;
			const missing = [!fg && text, !bg && background].filter(Boolean).join(' and ');
			console.log(`  FAIL  ${text} on ${background}: ${missing} is not set as a plain hex colour`);
			continue;
		}
		const value = ratio(fg, bg);
		const ok = value >= MINIMUM;
		if (!ok) failures++;
		console.log(`  ${ok ? 'ok  ' : 'FAIL'}  ${value.toFixed(2).padStart(5)}:1  ${text} ${fg} on ${background} ${bg}`);
	}
}

if (failures) {
	console.error(`check-contrast: ${failures} pair(s) under ${MINIMUM}:1 or not readable`);
	process.exit(1);
}
console.log(`check-contrast: every pair reaches ${MINIMUM}:1`);
