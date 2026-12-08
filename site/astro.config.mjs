// @ts-check
import { defineConfig } from 'astro/config';
import starlight from '@astrojs/starlight';
import starlightLinksValidator from 'starlight-links-validator';
import { base } from './site.mjs';
import { readmeDescription } from './scripts/readme.mjs';

export default defineConfig({
	site: 'https://ngwes.github.io',
	base,
	integrations: [
		starlight({
			title: 'ScriptBeam',
			// One hand-drawn SVG, the diagonal beam, is both the browser tab icon and the header logo
			favicon: '/favicon.svg',
			logo: { src: './src/assets/scriptbeam-mark.svg', alt: '' },
			// Font faces first (served from this site, SIL Open Font License 1.1, see public/fonts/),
			// then the ScriptBeam stylesheet. ec.config.mjs styles the code blocks.
			customCss: [
				'@fontsource/plus-jakarta-sans/400.css',
				'@fontsource/plus-jakarta-sans/400-italic.css',
				'@fontsource/plus-jakarta-sans/600.css',
				'@fontsource/plus-jakarta-sans/700.css',
				'@fontsource/plus-jakarta-sans/800.css',
				'@fontsource/jetbrains-mono/400.css',
				'@fontsource/jetbrains-mono/400-italic.css',
				'@fontsource/jetbrains-mono/600.css',
				'./src/styles/scriptbeam.css',
			],
			// The opening paragraph of README.md, read again at every build so that it follows the README
			description: readmeDescription(),
			social: [{ icon: 'github', label: 'GitHub', href: 'https://github.com/ngwes/ScriptBeam' }],
			// The validator stops the build on any internal link whose page or heading is missing. It
			// looks at URLs that begin with the base path, the form the page generator always uses.
			plugins: [starlightLinksValidator()],
			// The not-found page is src/content/docs/404.md, written by the page generator; Starlight's
			// built-in one is switched off so that the two do not compete for /404
			disable404Route: true,
			sidebar: [
				{ label: 'Overview', slug: 'index' },
				{ label: 'Guide', items: [{ autogenerate: { directory: 'guide' } }] },
			],
		}),
	],
});
