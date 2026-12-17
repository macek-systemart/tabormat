import { expect, type APIRequestContext, type Locator, type Page } from '@playwright/test';
import * as api from './api';

// Konverzace (vlákno zpráv) je na stránce jedna komponenta (`MailThreadConversation`): v detailu Pošty i v záložce E-maily přihlášky. Sbalená
// zpráva je jedno tlačítko se začátkem textu, rozbalená má hlavičky, text se sbalenými citacemi a přílohy.

/** Zpráva vlákna, jen pole, která e2e čte (`MailThreadMessageResponse`). */
export interface ThreadMessage {
  id: string;
  direction: 'Received' | 'Sent';
  subject: string;
  textBody: string | null;
  isTextStored: boolean;
}

/** Zprávy konverzace na stránce shora dolů, tedy od nejstarší. */
export const threadMessages = (scope: Page | Locator): Locator => scope.locator('[data-thread-message]');

/** Rozbalí zprávu, pokud rozbalená není. */
export async function expandMessage(message: Locator): Promise<void> {
  if ((await message.getAttribute('data-expanded')) !== 'true') {
    await message.locator('[data-thread-message-toggle]').click();
  }

  await expect(message).toHaveAttribute('data-expanded', 'true');
}

/** Text bez rozdílů v mezerách a koncích řádků: stránka dělí text na vlastní části a citace, MCP a API ho vrací celý. */
export const normalized = (text: string): string => text.replace(/\s+/g, ' ').trim();

/** Celý text zprávy tak, jak ho stránka ukáže (i se sbalenými citacemi), po rozbalení zprávy. */
export async function messageText(message: Locator): Promise<string> {
  await expandMessage(message);
  return normalized((await message.locator('[data-inbox-text] pre').allTextContents()).join('\n'));
}

/** Texty všech zpráv konverzace na stránce, od nejstarší. */
export async function messageTexts(scope: Page | Locator): Promise<string[]> {
  const texts: string[] = [];
  for (const message of await threadMessages(scope).all()) {
    texts.push(await messageText(message));
  }

  return texts;
}

/** Vlákno zprávy ze schránky (`GET …/inbox/threads/{threadId}`), zprávy od nejstarší. */
export async function threadOf(request: APIRequestContext, org: api.OrganizerAccount, emailId: string): Promise<{ id: string; messages: ThreadMessage[] }> {
  const detail = (await (await api.call(request, 'GET', `/api/organizers/${org.organizerId}/inbox/${emailId}`, { session: org })).json()) as { threadId: string };
  const thread = (await (await api.call(request, 'GET', `/api/organizers/${org.organizerId}/inbox/threads/${detail.threadId}`, { session: org })).json()) as {
    thread: { id: string };
    messages: { items: ThreadMessage[] };
  };
  return { id: thread.thread.id, messages: thread.messages.items.reverse() };
}
