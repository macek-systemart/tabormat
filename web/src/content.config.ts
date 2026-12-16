import { defineCollection } from 'astro:content';
import { z } from 'astro/zod';
import { docsLoader } from '@astrojs/starlight/loaders';
import { docsSchema } from '@astrojs/starlight/schema';

export const collections = {
  docs: defineCollection({
    loader: docsLoader(),
    // `obrazovky`: the screens a chapter of the manual describes, as in tests/e2e/routes.ts (checked by tools/manual.mjs).
    schema: docsSchema({ extend: z.object({ obrazovky: z.array(z.string()).optional() }) }),
  }),
};
