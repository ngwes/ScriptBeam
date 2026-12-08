import { defineCollection } from 'astro:content';
import { docsLoader, i18nLoader } from '@astrojs/starlight/loaders';
import { docsSchema, i18nSchema } from '@astrojs/starlight/schema';

export const collections = {
	// The pages that scripts/sync-content.mjs generates from README.md into src/content/docs/
	docs: defineCollection({ loader: docsLoader(), schema: docsSchema() }),
	// Translations of Starlight's interface strings. The site is English only and adds none, but
	// declaring the collection keeps Starlight from looking for it in vain at every build.
	i18n: defineCollection({ loader: i18nLoader(), schema: i18nSchema() }),
};
