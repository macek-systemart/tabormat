namespace Tabormat.Infrastructure.Data;

/// <summary>
/// Fills <c>ThreadKey</c> of the mail from before the threads (1.1.0): the statement of the migration that adds the column, after its columns and indexes. It goes through the received mail from the
/// oldest, as it would have arrived, and decides like <c>MailThreadResolver</c> does for new mail (a test runs both over the same mail and compares the keys). It stands here and not in the
/// migration, so the migration can be generated again without it being written again.
/// </summary>
public static class MailThreadBackfill
{
    public const string Sql = """
        DO $backfill$
        DECLARE
            mail record;
            named text[];
            chain text[];
            one text;
            thread uuid;
            root text;
        BEGIN
            -- An e-mail about an application starts a thread of its own; the answers sent from the mailbox follow with the message they answer.
            UPDATE "ApplicationEmailLogs" SET "ThreadKey" = COALESCE("EmailMessageId", "Id");

            FOR mail IN
                SELECT "Id", "OrganizerId", "MessageIdHeader", "InReplyTo", "References" FROM "InboundEmails" ORDER BY "ReceivedAt", "Id"
            LOOP
                named := array_remove(string_to_array(COALESCE(mail."InReplyTo", ''), ' '), '');
                chain := array_remove(string_to_array(mail."References", ' '), '');
                root := COALESCE(chain[1], named[1], mail."MessageIdHeader");
                thread := NULL;

                -- The nearest message of the organizer it names: In-Reply-To first, then References from the newest.
                FOREACH one IN ARRAY named || ARRAY(SELECT t.id FROM unnest(chain) WITH ORDINALITY AS t(id, n) ORDER BY t.n DESC)
                LOOP
                    SELECT e."ThreadKey" INTO thread FROM "InboundEmails" e
                    WHERE e."OrganizerId" = mail."OrganizerId" AND e."MessageIdHeader" = one
                        AND e."ThreadKey" <> '00000000-0000-0000-0000-000000000000';
                    EXIT WHEN thread IS NOT NULL;

                    IF one ~ '^[0-9A-Fa-f]{32}@' THEN
                        SELECT e."ThreadKey" INTO thread FROM "InboundEmailReplies" r JOIN "InboundEmails" e ON e."Id" = r."InboundEmailId"
                        WHERE e."OrganizerId" = mail."OrganizerId" AND r."EmailMessageId" = substring(one FROM 1 FOR 32)::uuid
                            AND e."ThreadKey" <> '00000000-0000-0000-0000-000000000000'
                        LIMIT 1;
                        EXIT WHEN thread IS NOT NULL;

                        SELECT l."ThreadKey" INTO thread FROM "ApplicationEmailLogs" l
                            JOIN "Applications" a ON a."Id" = l."ApplicationId" JOIN "Camps" c ON c."Id" = a."CampId"
                        WHERE c."OrganizerId" = mail."OrganizerId" AND l."EmailMessageId" = substring(one FROM 1 FOR 32)::uuid
                        LIMIT 1;
                        EXIT WHEN thread IS NOT NULL;
                    END IF;

                    -- Amazon SES replaces the Message-ID of a sent e-mail with its own.
                    IF one ~* '^[A-Za-z0-9._=+-]{1,128}@([^@]+[.])?amazonses[.]com[.]*$' THEN
                        SELECT l."ThreadKey" INTO thread FROM "ApplicationEmailLogs" l
                            JOIN "Applications" a ON a."Id" = l."ApplicationId" JOIN "Camps" c ON c."Id" = a."CampId"
                        WHERE c."OrganizerId" = mail."OrganizerId" AND l."ProviderMessageId" = split_part(one, '@', 1)
                        LIMIT 1;
                        EXIT WHEN thread IS NOT NULL;
                    END IF;
                END LOOP;

                -- Nothing it names is here: the key of the oldest identifier it carries (MailThreadKey.Of), or its own id without any.
                thread := COALESCE(thread, CASE
                    WHEN root IS NULL THEN mail."Id"
                    WHEN root ~ '^[0-9A-Fa-f]{32}@' THEN substring(root FROM 1 FOR 32)::uuid
                    ELSE substring(encode(sha256(convert_to(root, 'UTF8')), 'hex') FROM 1 FOR 32)::uuid
                END);

                UPDATE "InboundEmails" SET "ThreadKey" = thread WHERE "Id" = mail."Id";
                UPDATE "ApplicationEmailLogs" l SET "ThreadKey" = thread
                FROM "InboundEmailReplies" r WHERE r."InboundEmailId" = mail."Id" AND l."EmailMessageId" = r."EmailMessageId";
            END LOOP;
        END
        $backfill$;

        -- A row written without a key (the previous version still running while this one starts) is a thread of its own, never one thread with all the others like it.
        ALTER TABLE "InboundEmails" ALTER COLUMN "ThreadKey" SET DEFAULT gen_random_uuid();
        ALTER TABLE "ApplicationEmailLogs" ALTER COLUMN "ThreadKey" SET DEFAULT gen_random_uuid();
        """;
}
