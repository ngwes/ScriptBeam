// @ts-check
import { defineConfig } from 'astro/config';
import starlight from '@astrojs/starlight';
import starlightLinksValidator from 'starlight-links-validator';
import { base } from './site.mjs';

// https://astro.build/config
export default defineConfig({
	site: 'https://ngwes.github.io',
	base,
	integrations: [
		starlight({
			title: 'ScriptBeam',
			// The ScriptBeam mark, a diagonal beam: the same drawing serves as tab icon and header logo
			favicon: '/favicon.svg',
			logo: { src: './src/assets/scriptbeam-mark.svg', alt: '' },
			// The theme (src/styles/scriptbeam.css) and its fonts, self-hosted from npm and licensed
			// under the SIL Open Font License 1.1 (texts in public/fonts/). Code blocks: ec.config.mjs.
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
			description:
				'ScriptBeam runs C# script text against a context object and returns a result of the type you choose. The compiled code of every script can always be unloaded, so memory does not grow with the number of scripts or of executions.',
			social: [{ icon: 'github', label: 'GitHub', href: 'https://github.com/ngwes/ScriptBeam' }],
			// A link to a page or an anchor that does not exist fails the build. Only absolute links
			// (starting with the base) are checked, and those are the ones the sync script writes.
			plugins: [starlightLinksValidator()],
			sidebar: [
				{ label: 'Overview', slug: 'index' },
				{ label: 'Guide', items: [{ autogenerate: { directory: 'guide' } }] },
			],
		}),
	],
});
