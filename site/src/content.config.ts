import { defineCollection } from 'astro:content';
import { docsLoader } from '@astrojs/starlight/loaders';
import { docsSchema } from '@astrojs/starlight/schema';

// One collection, the pages scripts/sync-content.mjs writes into src/content/docs/
export const collections = {
	docs: defineCollection({ loader: docsLoader(), schema: docsSchema() }),
};
