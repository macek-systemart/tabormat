// @ts-check
import { defineConfig } from 'astro/config';
import starlight from '@astrojs/starlight';
import starlightLlmsTxt from 'starlight-llms-txt';

const repo = 'https://github.com/macek-systemart/tabormat';

// Web projektu Tabormat: Starlight (sitemap, vyhledávání Pagefind, llms.txt), vše statické a bez zdrojů z cizích domén.
export default defineConfig({
  site: 'https://tabormat.cz',
  integrations: [
    starlight({
      title: 'Tabormat',
      description:
        'Tabormat je svobodná aplikace pro pořadatele dětských táborů a příměstských akcí: online přihlášky, dokumenty, faktury, e-maily rodičům a AI asistent. Běží na vlastním serveru organizace.',
      defaultLocale: 'root',
      locales: { root: { label: 'Čeština', lang: 'cs' } },
      logo: { src: './src/assets/logo.svg' },
      favicon: '/favicon.svg',
      social: [{ icon: 'github', label: 'Zdrojový kód na GitHubu', href: repo }],
      editLink: { baseUrl: `${repo}/edit/main/web/` },
      customCss: ['./src/styles/custom.css'],
      components: {
        Footer: './src/components/Footer.astro',
        Hero: './src/components/Hero.astro',
      },
      head: [
        { tag: 'link', attrs: { rel: 'icon', type: 'image/png', sizes: '32x32', href: '/favicon-32x32.png' } },
        { tag: 'link', attrs: { rel: 'icon', type: 'image/png', sizes: '16x16', href: '/favicon-16x16.png' } },
        { tag: 'link', attrs: { rel: 'apple-touch-icon', sizes: '180x180', href: '/apple-touch-icon.png' } },
        {
          tag: 'link',
          attrs: {
            rel: 'preload',
            href: '/fonts/inter-latin-wght-normal.woff2',
            as: 'font',
            type: 'font/woff2',
            crossorigin: '',
          },
        },
        { tag: 'meta', attrs: { property: 'og:image', content: 'https://tabormat.cz/android-chrome-512x512.png' } },
      ],
      sidebar: [
        { label: 'Úvod', link: '/' },
        {
          label: 'Instalace',
          items: [
            { label: 'Přehled', link: '/instalace/' },
            { label: 'Vlastní server (VPS)', link: '/instalace/vps/' },
            { label: 'Railway', link: '/instalace/railway/' },
            { label: 'Render', link: '/instalace/render/' },
            { label: 'Limity hostingů a pošty', link: '/instalace/limity-hostingu/' },
          ],
        },
        {
          label: 'Návod',
          items: [
            {
              label: 'Začínáme',
              items: [
                { label: 'Kde začít', link: '/dokumentace/' },
                { label: 'Ukázka', link: '/dokumentace/ukazka/' },
                { label: 'První spuštění', link: '/dokumentace/prvni-spusteni/' },
                { label: 'Účet a přihlášení', link: '/dokumentace/ucet/' },
                { label: 'Profil a vlastní značka', link: '/dokumentace/vlastni-znacka/' },
                { label: 'Zásady pro pořadatele', link: '/dokumentace/zasady-pro-poradatele/' },
                { label: 'Časté otázky', link: '/dokumentace/caste-otazky/' },
              ],
            },
            {
              label: 'Pořadatel',
              items: [
                { label: 'Přehled', link: '/dokumentace/poradatel/prehled/' },
                { label: 'Tým', link: '/dokumentace/poradatel/tym/' },
                { label: 'Založení a úprava akce', link: '/dokumentace/poradatel/akce/' },
                { label: 'Pole přihlášky', link: '/dokumentace/poradatel/pole-prihlasky/' },
                { label: 'Detail akce', link: '/dokumentace/poradatel/detail-akce/' },
                { label: 'Šablony e-mailů', link: '/dokumentace/poradatel/sablony-emailu/' },
                { label: 'Přihlášky', link: '/dokumentace/poradatel/prihlasky/' },
                { label: 'Detail přihlášky', link: '/dokumentace/poradatel/detail-prihlasky/' },
                { label: 'Dokumenty', link: '/dokumentace/poradatel/dokumenty/' },
                { label: 'Žádosti o opravu', link: '/dokumentace/poradatel/zadosti-o-opravu/' },
                { label: 'Náhradníci', link: '/dokumentace/poradatel/nahradnici/' },
                { label: 'Den nástupu', link: '/dokumentace/poradatel/nastup/' },
                { label: 'Faktury a platby', link: '/dokumentace/poradatel/faktury/' },
                { label: 'Zprávy k přihláškám', link: '/dokumentace/poradatel/zpravy/' },
                { label: 'Pošta', link: '/dokumentace/poradatel/posta/' },
                { label: 'Hromadné e-maily', link: '/dokumentace/poradatel/hromadne-emaily/' },
                { label: 'Exporty a tisk', link: '/dokumentace/poradatel/exporty/' },
                { label: 'Výmaz údajů', link: '/dokumentace/poradatel/vymaz-udaju/' },
              ],
            },
            {
              label: 'Rodič',
              items: [
                { label: 'Výběr akce', link: '/dokumentace/rodic/katalog/' },
                { label: 'Přihláška dítěte', link: '/dokumentace/rodic/prihlaska/' },
                { label: 'Moje přihlášky', link: '/dokumentace/rodic/moje-prihlasky/' },
                { label: 'Moje děti', link: '/dokumentace/rodic/deti/' },
              ],
            },
            {
              label: 'Správa',
              items: [
                { label: 'Nastavení pošty', link: '/dokumentace/posta/' },
                { label: 'Přihlášení rodičů přes Google', link: '/dokumentace/prihlaseni-rodicu/' },
                { label: 'Zálohy a obnova', link: '/dokumentace/zalohy/' },
                { label: 'Aktualizace', link: '/dokumentace/aktualizace/' },
                { label: 'AI asistent', link: '/dokumentace/ai-asistent/' },
                { label: 'REST API', link: '/dokumentace/rest-api/' },
              ],
            },
          ],
        },
        { label: 'Pro AI agenty', link: '/pro-agenty/' },
        {
          label: 'Projekt',
          items: [
            { label: 'Podpořit projekt', link: '/podporit/' },
            { label: 'Kde hostovat', link: '/hosting/' },
            { label: 'Služby', link: '/sluzby/' },
            { label: 'Změny ve verzích', link: '/changelog/' },
          ],
        },
      ],
      plugins: [
        starlightLlmsTxt({
          projectName: 'Tabormat',
          description:
            'Tabormat je svobodná (MIT) samostatně hostovaná webová aplikace pro jednu organizaci, která pořádá dětské tábory a další akce v České republice. Pořadatel vypíše akci, rodiče podají online přihlášku, pořadatel ji schválí, vyfakturuje a komunikuje s rodiči e-mailem; AI aplikace se připojí přes MCP. Instaluje se jako jeden image Dockeru s PostgreSQL 17.',
          details: [
            'Důležité:',
            '',
            '- Jedna instalace = jedna organizace. Dokumentace a aplikace jsou česky.',
            '- Image `ghcr.io/macek-systemart/tabormat` (linux/amd64 a linux/arm64), port 8080, kontrola zdraví `/health`, trvalá složka `/data`.',
            '- Pošta jde jen přes SMTP organizace s přihlášením jménem a heslem; schránka přes IMAP nebo POP3. OAuth (Microsoft 365) aplikace neumí.',
            '- Instalační skill pro Claude Code: https://github.com/macek-systemart/tabormat/tree/main/skills/tabormat-install',
          ].join('\n'),
          optionalLinks: [
            { label: 'Zdrojový kód', url: repo, description: 'repozitář na GitHubu, licence MIT' },
            { label: 'AGENTS.md', url: `${repo}/blob/main/AGENTS.md`, description: 'pokyny pro vývojové agenty' },
            { label: 'Demo', url: 'https://demo.tabormat.cz', description: 'ukázková instance se smyšlenými daty' },
          ],
        }),
      ],
    }),
  ],
});
