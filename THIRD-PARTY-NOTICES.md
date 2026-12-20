# Komponenty třetích stran

Tabormat je pod licencí MIT (soubor `LICENSE`). Image `ghcr.io/macek-systemart/tabormat` obsahuje navíc komponenty třetích
stran pod jejich vlastními licencemi. Tento soubor je vypisuje. Generuje ho `node tools/gen-third-party-notices.mjs` z balíčků
NuGet serveru (`Tabormat.Api`) a části, která běží v prohlížeči (`Tabormat.Frontend`, WebAssembly); po změně balíčků ho
vygenerujte znovu (`--check` ověří, že odpovídá).

## QuestPDF 2026.9.2: komunitní licence, ne MIT

PDF (faktury, tištěné přihlášky, plakáty akcí, přehledy dopravy a prezence) vytváří knihovna
[QuestPDF](https://www.questpdf.com). QuestPDF **není pod licencí MIT** a licence MIT Tabormatu se na ni nevztahuje.
Licence v balíčku (soubor `LICENSE.md`, „Version 3.0“, „Effective Date: 6 July 2026“) o sobě říká: „This is
a source-available commercial license. It is not an OSI-approved open-source license, and the MIT License does not
govern use of the Software under this Community License.“

Kdo smí QuestPDF používat zdarma, určuje komunitní licence. Shrnutí z licence (citace v angličtině):

> In plain language: QuestPDF is free for individuals and businesses with annual gross revenue under USD 1,000,000, and
> for charitable organisations, academic institutions, and open-source projects. Public-sector entities and publicly traded
> companies are not eligible, regardless of revenue. All eligible users may use QuestPDF for commercial purposes. If you
> stop qualifying, you have a 90-day transition period to purchase a paid license.

Co to znamená pro provoz Tabormatu:

- **Veřejný sektor a firmy kótované na burze komunitní licenci nemají**, bez ohledu na obrat: „Public-sector entities and
  government agencies — other than academic institutions covered by category (4) — and publicly traded companies are not
  eligible for the Community License, regardless of revenue.“ Pro toho, kdo podmínky komunitní licence nesplňuje, průvodce
  licencí říká: „If your organisation does not qualify for the Community License, you must obtain a paid license before
  production use.“ Jestli to platí pro organizaci, která Tabormat jen provozuje (sama QuestPDF nevolá), licence výslovně
  neřeší (neověřeno); doporučujeme, aby se taková organizace před nasazením obrátila na QuestPDF.
- Ostatní organizace posoudí svou situaci podle kategorií licence, například „Small businesses“ (roční obrat pod
  1 000 000 USD za poslední uzavřené účetní období, počítaný za skupinu pod společnou kontrolou), „Charitable
  organisations“ nebo „Transitive dependency users“ (kdo QuestPDF sám nevolá a používá produkt, který na QuestPDF
  závisí). Jestli kategorie „Transitive dependency users“ kryje každého provozovatele vlastní instance Tabormatu, licence
  výslovně neuvádí (neověřeno).
- Licence QuestPDF se řídí polským právem. Kdo přestane splňovat podmínky, má na přechod na placenou licenci 90 dní.

Závazný je text licence: [Community License](https://www.questpdf.com/license/community.html), [průvodce výběrem
licence](https://www.questpdf.com/license/guide.html) a [ceník](https://www.questpdf.com/pricing). S nejasnostmi pomůže
QuestPDF na adrese contact@questpdf.com (uvedená v licenci). Tento souhrn není právní rada.

## Platforma a systémové balíčky image

| Komponenta | Licence | Odkud |
|---|---|---|
| .NET a ASP.NET Core (runtime v base image `mcr.microsoft.com/dotnet/aspnet:10.0`) | [MIT](https://spdx.org/licenses/MIT.html) | <https://github.com/dotnet/runtime>, <https://github.com/dotnet/aspnetcore> |
| .NET pro WebAssembly (runtime části v prohlížeči) | [MIT](https://spdx.org/licenses/MIT.html) | <https://github.com/dotnet/runtime> |
| Ubuntu (systém base image) | licence jednotlivých balíčků | v image `/usr/share/doc/<balíček>/copyright` |
| `postgresql-client-17` (`pg_dump` záloh, repozitář PGDG) | [PostgreSQL](https://spdx.org/licenses/PostgreSQL.html) | <https://www.postgresql.org/about/licence/> |
| `libfontconfig1` (písma pro QuestPDF) | licence balíčku | v image `/usr/share/doc/libfontconfig1/copyright` |

## Písma, ikony a CSS v aplikaci

| Komponenta | Licence | Odkud |
|---|---|---|
| Písmo Inter (`@fontsource-variable/inter` 5.3.0) | [OFL-1.1](https://spdx.org/licenses/OFL-1.1.html) | <https://github.com/rsms/inter> |
| Ikony Material Symbols (`material-symbols` 0.48.1) | [Apache-2.0](https://spdx.org/licenses/Apache-2.0.html) | <https://github.com/google/material-design-icons> |
| Tailwind CSS a `@tailwindcss/forms` (vygenerované CSS) | [MIT](https://spdx.org/licenses/MIT.html) | <https://github.com/tailwindlabs/tailwindcss> |

## Balíčky NuGet

Část „server“ běží v kontejneru, část „prohlížeč“ stahuje prohlížeč jako WebAssembly. Seznam vychází ze závislostí projektů;
publikovaná aplikace může pár z nich vynechat (sestavení ze sdíleného frameworku .NET, ořezání části v prohlížeči).

| Balíček | Verze | Část | Licence | Copyright |
|---|---|---|---|---|
| [ARSoft.Tools.Net](https://www.nuget.org/packages/ARSoft.Tools.Net/3.6.1) | 3.6.1 | server | [Apache-2.0](https://spdx.org/licenses/Apache-2.0.html) | Copyright 2010..2024 Alexander Reinert |
| [BCrypt.Net-Next](https://www.nuget.org/packages/BCrypt.Net-Next/4.2.0) | 4.2.0 | server | [MIT](https://spdx.org/licenses/MIT.html) | 2006-2021 Chris McKee, Ryan D. Emerl, Damien Miller |
| [BouncyCastle.Cryptography](https://www.nuget.org/packages/BouncyCastle.Cryptography/2.7.0) | 2.7.0 | server | [MIT](https://spdx.org/licenses/MIT.html) | Copyright © Legion of the Bouncy Castle Inc. 2000-2026 |
| [ClosedXML](https://www.nuget.org/packages/ClosedXML/0.105.1) | 0.105.1 | server | [MIT](https://spdx.org/licenses/MIT.html) | autoři: Jan Havlíček, Francois Botha, Aleksei Pankratev, Manuel de Leon, Amir Ghezelbash |
| [ClosedXML.Parser](https://www.nuget.org/packages/ClosedXML.Parser/2.0.0) | 2.0.0 | server | [MIT](https://spdx.org/licenses/MIT.html) | autoři: Jan Havlíček |
| [DnsClient](https://www.nuget.org/packages/DnsClient/1.8.0) | 1.8.0 | server | [Apache-2.0](https://spdx.org/licenses/Apache-2.0.html) | Copyright (c) 2024 Michael Conrad |
| [DocumentFormat.OpenXml](https://www.nuget.org/packages/DocumentFormat.OpenXml/3.1.1) | 3.1.1 | server | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [DocumentFormat.OpenXml.Framework](https://www.nuget.org/packages/DocumentFormat.OpenXml.Framework/3.1.1) | 3.1.1 | server | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [ExcelNumberFormat](https://www.nuget.org/packages/ExcelNumberFormat/1.1.0) | 1.1.0 | server | [MIT](https://spdx.org/licenses/MIT.html) | autoři: ExcelNumberFormat developers |
| [Fido2](https://www.nuget.org/packages/Fido2/4.3.3) | 4.3.3 | server | [MIT](https://spdx.org/licenses/MIT.html) | autoři: Fido2 |
| [Fido2.Models](https://www.nuget.org/packages/Fido2.Models/4.3.3) | 4.3.3 | server | [MIT](https://spdx.org/licenses/MIT.html) | autoři: Fido2.Models |
| [Fluxor](https://www.nuget.org/packages/Fluxor/6.11.0) | 6.11.0 | prohlížeč | [MIT](https://spdx.org/licenses/MIT.html) | Peter Morris |
| [Fluxor.Blazor.Web](https://www.nuget.org/packages/Fluxor.Blazor.Web/6.11.0) | 6.11.0 | prohlížeč | [MIT](https://spdx.org/licenses/MIT.html) | Peter Morris |
| [Fluxor.Blazor.Web.ReduxDevTools](https://www.nuget.org/packages/Fluxor.Blazor.Web.ReduxDevTools/6.11.0) | 6.11.0 | prohlížeč | [MIT](https://spdx.org/licenses/MIT.html) | Peter Morris |
| [libsodium](https://www.nuget.org/packages/libsodium/1.0.20.1) | 1.0.20.1 | server | [ISC](https://spdx.org/licenses/ISC.html) | © 2024 Frank Denis |
| [MailKit](https://www.nuget.org/packages/MailKit/5.0.0) | 5.0.0 | server | [MIT](https://spdx.org/licenses/MIT.html) | .NET Foundation and Contributors |
| [Microsoft.AspNetCore.Authentication.JwtBearer](https://www.nuget.org/packages/Microsoft.AspNetCore.Authentication.JwtBearer/10.0.16) | 10.0.16 | server | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.AspNetCore.Authorization](https://www.nuget.org/packages/Microsoft.AspNetCore.Authorization/10.0.16) | 10.0.16 | prohlížeč | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.AspNetCore.Components](https://www.nuget.org/packages/Microsoft.AspNetCore.Components/10.0.16) | 10.0.16 | prohlížeč | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.AspNetCore.Components.Authorization](https://www.nuget.org/packages/Microsoft.AspNetCore.Components.Authorization/10.0.16) | 10.0.16 | prohlížeč | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.AspNetCore.Components.Forms](https://www.nuget.org/packages/Microsoft.AspNetCore.Components.Forms/10.0.16) | 10.0.16 | prohlížeč | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.AspNetCore.Components.Web](https://www.nuget.org/packages/Microsoft.AspNetCore.Components.Web/10.0.16) | 10.0.16 | prohlížeč | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.AspNetCore.Components.WebAssembly](https://www.nuget.org/packages/Microsoft.AspNetCore.Components.WebAssembly/10.0.16) | 10.0.16 | prohlížeč | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.AspNetCore.Metadata](https://www.nuget.org/packages/Microsoft.AspNetCore.Metadata/10.0.16) | 10.0.16 | prohlížeč | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.AspNetCore.OpenApi](https://www.nuget.org/packages/Microsoft.AspNetCore.OpenApi/10.0.16) | 10.0.16 | server | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.Bcl.Cryptography](https://www.nuget.org/packages/Microsoft.Bcl.Cryptography/10.0.16) | 10.0.16 | server, prohlížeč | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.Bcl.Memory](https://www.nuget.org/packages/Microsoft.Bcl.Memory/9.0.14) | 9.0.14 | server | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.EntityFrameworkCore](https://www.nuget.org/packages/Microsoft.EntityFrameworkCore/10.0.16) | 10.0.16 | server | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.EntityFrameworkCore.Abstractions](https://www.nuget.org/packages/Microsoft.EntityFrameworkCore.Abstractions/10.0.16) | 10.0.16 | server | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.EntityFrameworkCore.Relational](https://www.nuget.org/packages/Microsoft.EntityFrameworkCore.Relational/10.0.16) | 10.0.16 | server | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.Extensions.AI.Abstractions](https://www.nuget.org/packages/Microsoft.Extensions.AI.Abstractions/10.11.0) | 10.11.0 | server | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.Extensions.AmbientMetadata.Application](https://www.nuget.org/packages/Microsoft.Extensions.AmbientMetadata.Application/10.11.1) | 10.11.1 | server | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.Extensions.Compliance.Abstractions](https://www.nuget.org/packages/Microsoft.Extensions.Compliance.Abstractions/10.11.1) | 10.11.1 | server | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.Extensions.Configuration](https://www.nuget.org/packages/Microsoft.Extensions.Configuration/10.0.16) | 10.0.16 | prohlížeč | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.Extensions.Configuration.Abstractions](https://www.nuget.org/packages/Microsoft.Extensions.Configuration.Abstractions/10.0.16) | 10.0.16 | prohlížeč | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.Extensions.Configuration.Binder](https://www.nuget.org/packages/Microsoft.Extensions.Configuration.Binder/10.0.16) | 10.0.16 | prohlížeč | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.Extensions.Configuration.FileExtensions](https://www.nuget.org/packages/Microsoft.Extensions.Configuration.FileExtensions/10.0.16) | 10.0.16 | prohlížeč | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.Extensions.Configuration.Json](https://www.nuget.org/packages/Microsoft.Extensions.Configuration.Json/10.0.16) | 10.0.16 | prohlížeč | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.Extensions.DependencyInjection](https://www.nuget.org/packages/Microsoft.Extensions.DependencyInjection/10.0.16) | 10.0.16 | prohlížeč | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.Extensions.DependencyInjection.Abstractions](https://www.nuget.org/packages/Microsoft.Extensions.DependencyInjection.Abstractions/10.0.16) | 10.0.16 | prohlížeč | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.Extensions.DependencyInjection.AutoActivation](https://www.nuget.org/packages/Microsoft.Extensions.DependencyInjection.AutoActivation/10.11.1) | 10.11.1 | server | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.Extensions.DependencyModel](https://www.nuget.org/packages/Microsoft.Extensions.DependencyModel/10.0.16) | 10.0.16 | server | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.Extensions.Diagnostics](https://www.nuget.org/packages/Microsoft.Extensions.Diagnostics/10.0.16) | 10.0.16 | prohlížeč | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.Extensions.Diagnostics.Abstractions](https://www.nuget.org/packages/Microsoft.Extensions.Diagnostics.Abstractions/10.0.16) | 10.0.16 | prohlížeč | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.Extensions.Diagnostics.ExceptionSummarization](https://www.nuget.org/packages/Microsoft.Extensions.Diagnostics.ExceptionSummarization/10.11.1) | 10.11.1 | server | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.Extensions.FileProviders.Abstractions](https://www.nuget.org/packages/Microsoft.Extensions.FileProviders.Abstractions/10.0.16) | 10.0.16 | prohlížeč | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.Extensions.FileProviders.Physical](https://www.nuget.org/packages/Microsoft.Extensions.FileProviders.Physical/10.0.16) | 10.0.16 | prohlížeč | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.Extensions.FileSystemGlobbing](https://www.nuget.org/packages/Microsoft.Extensions.FileSystemGlobbing/10.0.16) | 10.0.16 | prohlížeč | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.Extensions.Http](https://www.nuget.org/packages/Microsoft.Extensions.Http/10.0.16) | 10.0.16 | prohlížeč | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.Extensions.Http.Diagnostics](https://www.nuget.org/packages/Microsoft.Extensions.Http.Diagnostics/10.11.1) | 10.11.1 | server | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.Extensions.Http.Resilience](https://www.nuget.org/packages/Microsoft.Extensions.Http.Resilience/10.11.1) | 10.11.1 | server | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.Extensions.Logging](https://www.nuget.org/packages/Microsoft.Extensions.Logging/10.0.16) | 10.0.16 | prohlížeč | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.Extensions.Logging.Abstractions](https://www.nuget.org/packages/Microsoft.Extensions.Logging.Abstractions/10.0.16) | 10.0.16 | prohlížeč | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.Extensions.Options](https://www.nuget.org/packages/Microsoft.Extensions.Options/10.0.16) | 10.0.16 | prohlížeč | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.Extensions.Options.ConfigurationExtensions](https://www.nuget.org/packages/Microsoft.Extensions.Options.ConfigurationExtensions/10.0.16) | 10.0.16 | prohlížeč | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.Extensions.Primitives](https://www.nuget.org/packages/Microsoft.Extensions.Primitives/10.0.16) | 10.0.16 | prohlížeč | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.Extensions.Resilience](https://www.nuget.org/packages/Microsoft.Extensions.Resilience/10.11.1) | 10.11.1 | server | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.Extensions.ServiceDiscovery](https://www.nuget.org/packages/Microsoft.Extensions.ServiceDiscovery/10.11.1) | 10.11.1 | server | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.Extensions.ServiceDiscovery.Abstractions](https://www.nuget.org/packages/Microsoft.Extensions.ServiceDiscovery.Abstractions/10.11.1) | 10.11.1 | server | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.Extensions.Telemetry](https://www.nuget.org/packages/Microsoft.Extensions.Telemetry/10.11.1) | 10.11.1 | server | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.Extensions.Telemetry.Abstractions](https://www.nuget.org/packages/Microsoft.Extensions.Telemetry.Abstractions/10.11.1) | 10.11.1 | server | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.Extensions.Validation](https://www.nuget.org/packages/Microsoft.Extensions.Validation/10.0.16) | 10.0.16 | prohlížeč | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.IdentityModel.Abstractions](https://www.nuget.org/packages/Microsoft.IdentityModel.Abstractions/8.23.0) | 8.23.0 | server, prohlížeč | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.IdentityModel.JsonWebTokens](https://www.nuget.org/packages/Microsoft.IdentityModel.JsonWebTokens/8.23.0) | 8.23.0 | server, prohlížeč | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.IdentityModel.Logging](https://www.nuget.org/packages/Microsoft.IdentityModel.Logging/8.23.0) | 8.23.0 | server, prohlížeč | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.IdentityModel.Protocols](https://www.nuget.org/packages/Microsoft.IdentityModel.Protocols/8.19.2) | 8.19.2 | server | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.IdentityModel.Protocols.OpenIdConnect](https://www.nuget.org/packages/Microsoft.IdentityModel.Protocols.OpenIdConnect/8.19.2) | 8.19.2 | server | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.IdentityModel.Tokens](https://www.nuget.org/packages/Microsoft.IdentityModel.Tokens/8.23.0) | 8.23.0 | server, prohlížeč | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.JSInterop](https://www.nuget.org/packages/Microsoft.JSInterop/10.0.16) | 10.0.16 | prohlížeč | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.JSInterop.WebAssembly](https://www.nuget.org/packages/Microsoft.JSInterop.WebAssembly/10.0.16) | 10.0.16 | prohlížeč | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.OpenApi](https://www.nuget.org/packages/Microsoft.OpenApi/2.13.0) | 2.13.0 | server | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [Microsoft.Win32.SystemEvents](https://www.nuget.org/packages/Microsoft.Win32.SystemEvents/6.0.0) | 6.0.0 | server | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [MimeKit.Core](https://www.nuget.org/packages/MimeKit.Core/5.0.0) | 5.0.0 | server | [MIT](https://spdx.org/licenses/MIT.html) | .NET Foundation and Contributors |
| [MimeKit.Cryptography](https://www.nuget.org/packages/MimeKit.Cryptography/5.0.0) | 5.0.0 | server | [MIT](https://spdx.org/licenses/MIT.html) | .NET Foundation and Contributors |
| [ModelContextProtocol](https://www.nuget.org/packages/ModelContextProtocol/2.4.1) | 2.4.1 | server | [Apache-2.0](https://spdx.org/licenses/Apache-2.0.html) | © Model Context Protocol a Series of LF Projects, LLC. |
| [ModelContextProtocol.AspNetCore](https://www.nuget.org/packages/ModelContextProtocol.AspNetCore/2.4.1) | 2.4.1 | server | [Apache-2.0](https://spdx.org/licenses/Apache-2.0.html) | © Model Context Protocol a Series of LF Projects, LLC. |
| [ModelContextProtocol.Core](https://www.nuget.org/packages/ModelContextProtocol.Core/2.4.1) | 2.4.1 | server | [Apache-2.0](https://spdx.org/licenses/Apache-2.0.html) | © Model Context Protocol a Series of LF Projects, LLC. |
| [Npgsql](https://www.nuget.org/packages/Npgsql/10.0.4) | 10.0.4 | server | [PostgreSQL](https://spdx.org/licenses/PostgreSQL.html) | Copyright 2025 © The Npgsql Development Team |
| [Npgsql.EntityFrameworkCore.PostgreSQL](https://www.nuget.org/packages/Npgsql.EntityFrameworkCore.PostgreSQL/10.0.4) | 10.0.4 | server | [PostgreSQL](https://spdx.org/licenses/PostgreSQL.html) | Copyright 2025 © The Npgsql Development Team |
| [NSec.Cryptography](https://www.nuget.org/packages/NSec.Cryptography/25.4.0) | 25.4.0 | server | [MIT](https://spdx.org/licenses/MIT.html) | © 2025 Klaus Hartke |
| [OpenTelemetry](https://www.nuget.org/packages/OpenTelemetry/1.21.0) | 1.21.0 | server | [Apache-2.0](https://spdx.org/licenses/Apache-2.0.html) | Copyright The OpenTelemetry Authors |
| [OpenTelemetry.Api](https://www.nuget.org/packages/OpenTelemetry.Api/1.21.0) | 1.21.0 | server | [Apache-2.0](https://spdx.org/licenses/Apache-2.0.html) | Copyright The OpenTelemetry Authors |
| [OpenTelemetry.Api.ProviderBuilderExtensions](https://www.nuget.org/packages/OpenTelemetry.Api.ProviderBuilderExtensions/1.21.0) | 1.21.0 | server | [Apache-2.0](https://spdx.org/licenses/Apache-2.0.html) | Copyright The OpenTelemetry Authors |
| [OpenTelemetry.Exporter.OpenTelemetryProtocol](https://www.nuget.org/packages/OpenTelemetry.Exporter.OpenTelemetryProtocol/1.21.0) | 1.21.0 | server | [Apache-2.0](https://spdx.org/licenses/Apache-2.0.html) | Copyright The OpenTelemetry Authors |
| [OpenTelemetry.Extensions.Hosting](https://www.nuget.org/packages/OpenTelemetry.Extensions.Hosting/1.21.0) | 1.21.0 | server | [Apache-2.0](https://spdx.org/licenses/Apache-2.0.html) | Copyright The OpenTelemetry Authors |
| [OpenTelemetry.Instrumentation.AspNetCore](https://www.nuget.org/packages/OpenTelemetry.Instrumentation.AspNetCore/1.21.0) | 1.21.0 | server | [Apache-2.0](https://spdx.org/licenses/Apache-2.0.html) | Copyright The OpenTelemetry Authors |
| [OpenTelemetry.Instrumentation.Http](https://www.nuget.org/packages/OpenTelemetry.Instrumentation.Http/1.21.0) | 1.21.0 | server | [Apache-2.0](https://spdx.org/licenses/Apache-2.0.html) | Copyright The OpenTelemetry Authors |
| [OpenTelemetry.Instrumentation.Runtime](https://www.nuget.org/packages/OpenTelemetry.Instrumentation.Runtime/1.21.0) | 1.21.0 | server | [Apache-2.0](https://spdx.org/licenses/Apache-2.0.html) | Copyright The OpenTelemetry Authors |
| [PdfPig](https://www.nuget.org/packages/PdfPig/0.1.16) | 0.1.16 | server | [Apache-2.0](https://spdx.org/licenses/Apache-2.0.html) | autoři: UglyToad |
| [Polly.Core](https://www.nuget.org/packages/Polly.Core/8.4.2) | 8.4.2 | server | [BSD-3-Clause](https://spdx.org/licenses/BSD-3-Clause.html) | Copyright (c) 2024, App vNext |
| [Polly.Extensions](https://www.nuget.org/packages/Polly.Extensions/8.4.2) | 8.4.2 | server | [BSD-3-Clause](https://spdx.org/licenses/BSD-3-Clause.html) | Copyright (c) 2024, App vNext |
| [Polly.RateLimiting](https://www.nuget.org/packages/Polly.RateLimiting/8.4.2) | 8.4.2 | server | [BSD-3-Clause](https://spdx.org/licenses/BSD-3-Clause.html) | Copyright (c) 2024, App vNext |
| [QRCoder](https://www.nuget.org/packages/QRCoder/1.9.0) | 1.9.0 | server | [MIT](https://spdx.org/licenses/MIT.html) | Copyright © 2013-2025 Raffael Herrmann. Copyright © 2024-2025 Shane Krueger. All rights reserved. |
| [QuestPDF](https://www.nuget.org/packages/QuestPDF/2026.9.2) | 2026.9.2 | server | vlastní (`LICENSE.md` v balíčku) | Marcin Ziąbek, QuestPDF contributors |
| [RBush.Signed](https://www.nuget.org/packages/RBush.Signed/4.0.0) | 4.0.0 | server | [MIT](https://spdx.org/licenses/MIT.html) | Copyright © 2017-2024 Turning Code, LLC (and others) |
| [Scalar.AspNetCore](https://www.nuget.org/packages/Scalar.AspNetCore/2.21.0) | 2.21.0 | server | [MIT](https://spdx.org/licenses/MIT.html) | autoři: Scalar |
| [Serilog](https://www.nuget.org/packages/Serilog/4.3.1) | 4.3.1 | server | [Apache-2.0](https://spdx.org/licenses/Apache-2.0.html) | Copyright © Serilog Contributors |
| [Serilog.AspNetCore](https://www.nuget.org/packages/Serilog.AspNetCore/10.0.0) | 10.0.0 | server | [Apache-2.0](https://spdx.org/licenses/Apache-2.0.html) | autoři: Microsoft,Serilog Contributors |
| [Serilog.Enrichers.Environment](https://www.nuget.org/packages/Serilog.Enrichers.Environment/3.0.1) | 3.0.1 | server | [Apache-2.0](https://spdx.org/licenses/Apache-2.0.html) | autoři: Serilog Contributors |
| [Serilog.Enrichers.Thread](https://www.nuget.org/packages/Serilog.Enrichers.Thread/4.0.0) | 4.0.0 | server | [Apache-2.0](https://spdx.org/licenses/Apache-2.0.html) | autoři: Serilog Contributors |
| [Serilog.Extensions.Hosting](https://www.nuget.org/packages/Serilog.Extensions.Hosting/10.0.0) | 10.0.0 | server | [Apache-2.0](https://spdx.org/licenses/Apache-2.0.html) | autoři: Microsoft,Serilog Contributors |
| [Serilog.Extensions.Logging](https://www.nuget.org/packages/Serilog.Extensions.Logging/10.0.0) | 10.0.0 | server | [Apache-2.0](https://spdx.org/licenses/Apache-2.0.html) | autoři: Microsoft,Serilog Contributors |
| [Serilog.Formatting.Compact](https://www.nuget.org/packages/Serilog.Formatting.Compact/3.0.0) | 3.0.0 | server | [Apache-2.0](https://spdx.org/licenses/Apache-2.0.html) | autoři: Serilog Contributors |
| [Serilog.Settings.Configuration](https://www.nuget.org/packages/Serilog.Settings.Configuration/10.0.0) | 10.0.0 | server | [Apache-2.0](https://spdx.org/licenses/Apache-2.0.html) | autoři: Serilog Contributors |
| [Serilog.Sinks.Console](https://www.nuget.org/packages/Serilog.Sinks.Console/6.1.1) | 6.1.1 | server | [Apache-2.0](https://spdx.org/licenses/Apache-2.0.html) | autoři: Serilog Contributors |
| [Serilog.Sinks.Debug](https://www.nuget.org/packages/Serilog.Sinks.Debug/3.0.0) | 3.0.0 | server | [Apache-2.0](https://spdx.org/licenses/Apache-2.0.html) | autoři: Serilog Contributors |
| [Serilog.Sinks.File](https://www.nuget.org/packages/Serilog.Sinks.File/7.0.0) | 7.0.0 | server | [Apache-2.0](https://spdx.org/licenses/Apache-2.0.html) | autoři: Serilog Contributors |
| [Serilog.Sinks.Seq](https://www.nuget.org/packages/Serilog.Sinks.Seq/9.1.0) | 9.1.0 | server | [Apache-2.0](https://spdx.org/licenses/Apache-2.0.html) | Copyright © Serilog Contributors, Serilog.Sinks.Seq Contributors, Datalust Pty Ltd. |
| [SixLabors.Fonts](https://www.nuget.org/packages/SixLabors.Fonts/1.0.0) | 1.0.0 | server | [Apache-2.0](https://spdx.org/licenses/Apache-2.0.html) | Copyright © Six Labors |
| [SkiaSharp](https://www.nuget.org/packages/SkiaSharp/4.155.0) | 4.155.0 | server | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [SkiaSharp.NativeAssets.Linux.NoDependencies](https://www.nuget.org/packages/SkiaSharp.NativeAssets.Linux.NoDependencies/4.155.0) | 4.155.0 | server | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [System.Diagnostics.DiagnosticSource](https://www.nuget.org/packages/System.Diagnostics.DiagnosticSource/11.0.0) | 11.0.0 | server | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [System.Drawing.Common](https://www.nuget.org/packages/System.Drawing.Common/6.0.0) | 6.0.0 | server | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [System.IdentityModel.Tokens.Jwt](https://www.nuget.org/packages/System.IdentityModel.Tokens.Jwt/8.23.0) | 8.23.0 | server, prohlížeč | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [System.IO.Packaging](https://www.nuget.org/packages/System.IO.Packaging/8.0.1) | 8.0.1 | server | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |
| [System.Security.Cryptography.Pkcs](https://www.nuget.org/packages/System.Security.Cryptography.Pkcs/10.0.16) | 10.0.16 | server | [MIT](https://spdx.org/licenses/MIT.html) | © Microsoft Corporation. All rights reserved. |

Tyto balíčky obsahují navíc soubor s licencemi kódu, který převzaly (THIRD-PARTY-NOTICES, NOTICE); jeho text je v balíčku
na nuget.org: Microsoft.AspNetCore.Authentication.JwtBearer, Microsoft.AspNetCore.Authorization, Microsoft.AspNetCore.Components, Microsoft.AspNetCore.Components.Authorization, Microsoft.AspNetCore.Components.Forms, Microsoft.AspNetCore.Components.Web, Microsoft.AspNetCore.Components.WebAssembly, Microsoft.AspNetCore.Metadata, Microsoft.AspNetCore.OpenApi, Microsoft.Bcl.Cryptography, Microsoft.Bcl.Memory, Microsoft.Extensions.Configuration, Microsoft.Extensions.Configuration.Abstractions, Microsoft.Extensions.Configuration.Binder, Microsoft.Extensions.Configuration.FileExtensions, Microsoft.Extensions.Configuration.Json, Microsoft.Extensions.DependencyInjection, Microsoft.Extensions.DependencyInjection.Abstractions, Microsoft.Extensions.DependencyModel, Microsoft.Extensions.Diagnostics, Microsoft.Extensions.Diagnostics.Abstractions, Microsoft.Extensions.FileProviders.Abstractions, Microsoft.Extensions.FileProviders.Physical, Microsoft.Extensions.FileSystemGlobbing, Microsoft.Extensions.Http, Microsoft.Extensions.Logging, Microsoft.Extensions.Logging.Abstractions, Microsoft.Extensions.Options, Microsoft.Extensions.Options.ConfigurationExtensions, Microsoft.Extensions.Primitives, Microsoft.Extensions.Validation, Microsoft.JSInterop, Microsoft.JSInterop.WebAssembly, Microsoft.Win32.SystemEvents, NSec.Cryptography, OpenTelemetry, OpenTelemetry.Api, OpenTelemetry.Api.ProviderBuilderExtensions, OpenTelemetry.Exporter.OpenTelemetryProtocol, OpenTelemetry.Extensions.Hosting, SkiaSharp.NativeAssets.Linux.NoDependencies, System.Diagnostics.DiagnosticSource, System.Drawing.Common, System.IO.Packaging, System.Security.Cryptography.Pkcs.

## Texty licencí z balíčků

Texty licencí, které balíčky přikládají jako soubor. U balíčků bez souboru platí text licence podle odkazu v tabulce
a copyright ze sloupce Copyright.

### BouncyCastle.Cryptography

```text
MIT License (https://opensource.org/licenses/MIT)

Copyright (c) 2000-2026 The Legion of the Bouncy Castle Inc. (https://www.bouncycastle.org).
Permission is hereby granted, free of charge, to any person obtaining a copy of this software and
associated documentation files (the "Software"), to deal in the Software without restriction,
including without limitation the rights to use, copy, modify, merge, publish, distribute,
sub license, and/or sell copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions: The above copyright notice and this
permission notice shall be included in all copies or substantial portions of the Software.

**THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT
NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND
NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM,
DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT
OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.**
```

### libsodium

```text
/*
 * ISC License
 *
 * Copyright (c) 2013-2024
 * Frank Denis <j at pureftpd dot org>
 *
 * Permission to use, copy, modify, and/or distribute this software for any
 * purpose with or without fee is hereby granted, provided that the above
 * copyright notice and this permission notice appear in all copies.
 *
 * THE SOFTWARE IS PROVIDED "AS IS" AND THE AUTHOR DISCLAIMS ALL WARRANTIES
 * WITH REGARD TO THIS SOFTWARE INCLUDING ALL IMPLIED WARRANTIES OF
 * MERCHANTABILITY AND FITNESS. IN NO EVENT SHALL THE AUTHOR BE LIABLE FOR
 * ANY SPECIAL, DIRECT, INDIRECT, OR CONSEQUENTIAL DAMAGES OR ANY DAMAGES
 * WHATSOEVER RESULTING FROM LOSS OF USE, DATA OR PROFITS, WHETHER IN AN
 * ACTION OF CONTRACT, NEGLIGENCE OR OTHER TORTIOUS ACTION, ARISING OUT OF
 * OR IN CONNECTION WITH THE USE OR PERFORMANCE OF THIS SOFTWARE.
 */
```

### Microsoft.Bcl.Memory, Microsoft.Win32.SystemEvents, System.Drawing.Common, System.IO.Packaging

```text
The MIT License (MIT)

Copyright (c) .NET Foundation and Contributors

All rights reserved.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

### NSec.Cryptography

```text
MIT License

Copyright (c) 2025 Klaus Hartke

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

### OpenTelemetry, OpenTelemetry.Api, OpenTelemetry.Api.ProviderBuilderExtensions, OpenTelemetry.Exporter.OpenTelemetryProtocol, OpenTelemetry.Extensions.Hosting, OpenTelemetry.Instrumentation.AspNetCore, OpenTelemetry.Instrumentation.Http, OpenTelemetry.Instrumentation.Runtime

```text
Apache License
                           Version 2.0, January 2004
                        http://www.apache.org/licenses/

   TERMS AND CONDITIONS FOR USE, REPRODUCTION, AND DISTRIBUTION

   1. Definitions.

      "License" shall mean the terms and conditions for use, reproduction,
      and distribution as defined by Sections 1 through 9 of this document.

      "Licensor" shall mean the copyright owner or entity authorized by
      the copyright owner that is granting the License.

      "Legal Entity" shall mean the union of the acting entity and all
      other entities that control, are controlled by, or are under common
      control with that entity. For the purposes of this definition,
      "control" means (i) the power, direct or indirect, to cause the
      direction or management of such entity, whether by contract or
      otherwise, or (ii) ownership of fifty percent (50%) or more of the
      outstanding shares, or (iii) beneficial ownership of such entity.

      "You" (or "Your") shall mean an individual or Legal Entity
      exercising permissions granted by this License.

      "Source" form shall mean the preferred form for making modifications,
      including but not limited to software source code, documentation
      source, and configuration files.

      "Object" form shall mean any form resulting from mechanical
      transformation or translation of a Source form, including but
      not limited to compiled object code, generated documentation,
      and conversions to other media types.

      "Work" shall mean the work of authorship, whether in Source or
      Object form, made available under the License, as indicated by a
      copyright notice that is included in or attached to the work
      (an example is provided in the Appendix below).

      "Derivative Works" shall mean any work, whether in Source or Object
      form, that is based on (or derived from) the Work and for which the
      editorial revisions, annotations, elaborations, or other modifications
      represent, as a whole, an original work of authorship. For the purposes
      of this License, Derivative Works shall not include works that remain
      separable from, or merely link (or bind by name) to the interfaces of,
      the Work and Derivative Works thereof.

      "Contribution" shall mean any work of authorship, including
      the original version of the Work and any modifications or additions
      to that Work or Derivative Works thereof, that is intentionally
      submitted to Licensor for inclusion in the Work by the copyright owner
      or by an individual or Legal Entity authorized to submit on behalf of
      the copyright owner. For the purposes of this definition, "submitted"
      means any form of electronic, verbal, or written communication sent
      to the Licensor or its representatives, including but not limited to
      communication on electronic mailing lists, source code control systems,
      and issue tracking systems that are managed by, or on behalf of, the
      Licensor for the purpose of discussing and improving the Work, but
      excluding communication that is conspicuously marked or otherwise
      designated in writing by the copyright owner as "Not a Contribution."

      "Contributor" shall mean Licensor and any individual or Legal Entity
      on behalf of whom a Contribution has been received by Licensor and
      subsequently incorporated within the Work.

   2. Grant of Copyright License. Subject to the terms and conditions of
      this License, each Contributor hereby grants to You a perpetual,
      worldwide, non-exclusive, no-charge, royalty-free, irrevocable
      copyright license to reproduce, prepare Derivative Works of,
      publicly display, publicly perform, sublicense, and distribute the
      Work and such Derivative Works in Source or Object form.

   3. Grant of Patent License. Subject to the terms and conditions of
      this License, each Contributor hereby grants to You a perpetual,
      worldwide, non-exclusive, no-charge, royalty-free, irrevocable
      (except as stated in this section) patent license to make, have made,
      use, offer to sell, sell, import, and otherwise transfer the Work,
      where such license applies only to those patent claims licensable
      by such Contributor that are necessarily infringed by their
      Contribution(s) alone or by combination of their Contribution(s)
      with the Work to which such Contribution(s) was submitted. If You
      institute patent litigation against any entity (including a
      cross-claim or counterclaim in a lawsuit) alleging that the Work
      or a Contribution incorporated within the Work constitutes direct
      or contributory patent infringement, then any patent licenses
      granted to You under this License for that Work shall terminate
      as of the date such litigation is filed.

   4. Redistribution. You may reproduce and distribute copies of the
      Work or Derivative Works thereof in any medium, with or without
      modifications, and in Source or Object form, provided that You
      meet the following conditions:

      (a) You must give any other recipients of the Work or
          Derivative Works a copy of this License; and

      (b) You must cause any modified files to carry prominent notices
          stating that You changed the files; and

      (c) You must retain, in the Source form of any Derivative Works
          that You distribute, all copyright, patent, trademark, and
          attribution notices from the Source form of the Work,
          excluding those notices that do not pertain to any part of
          the Derivative Works; and

      (d) If the Work includes a "NOTICE" text file as part of its
          distribution, then any Derivative Works that You distribute must
          include a readable copy of the attribution notices contained
          within such NOTICE file, excluding those notices that do not
          pertain to any part of the Derivative Works, in at least one
          of the following places: within a NOTICE text file distributed
          as part of the Derivative Works; within the Source form or
          documentation, if provided along with the Derivative Works; or,
          within a display generated by the Derivative Works, if and
          wherever such third-party notices normally appear. The contents
          of the NOTICE file are for informational purposes only and
          do not modify the License. You may add Your own attribution
          notices within Derivative Works that You distribute, alongside
          or as an addendum to the NOTICE text from the Work, provided
          that such additional attribution notices cannot be construed
          as modifying the License.

      You may add Your own copyright statement to Your modifications and
      may provide additional or different license terms and conditions
      for use, reproduction, or distribution of Your modifications, or
      for any such Derivative Works as a whole, provided Your use,
      reproduction, and distribution of the Work otherwise complies with
      the conditions stated in this License.

   5. Submission of Contributions. Unless You explicitly state otherwise,
      any Contribution intentionally submitted for inclusion in the Work
      by You to the Licensor shall be under the terms and conditions of
      this License, without any additional terms or conditions.
      Notwithstanding the above, nothing herein shall supersede or modify
      the terms of any separate license agreement you may have executed
      with Licensor regarding such Contributions.

   6. Trademarks. This License does not grant permission to use the trade
      names, trademarks, service marks, or product names of the Licensor,
      except as required for reasonable and customary use in describing the
      origin of the Work and reproducing the content of the NOTICE file.

   7. Disclaimer of Warranty. Unless required by applicable law or
      agreed to in writing, Licensor provides the Work (and each
      Contributor provides its Contributions) on an "AS IS" BASIS,
      WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or
      implied, including, without limitation, any warranties or conditions
      of TITLE, NON-INFRINGEMENT, MERCHANTABILITY, or FITNESS FOR A
      PARTICULAR PURPOSE. You are solely responsible for determining the
      appropriateness of using or redistributing the Work and assume any
      risks associated with Your exercise of permissions under this License.

   8. Limitation of Liability. In no event and under no legal theory,
      whether in tort (including negligence), contract, or otherwise,
      unless required by applicable law (such as deliberate and grossly
      negligent acts) or agreed to in writing, shall any Contributor be
      liable to You for damages, including any direct, indirect, special,
      incidental, or consequential damages of any character arising as a
      result of this License or out of the use or inability to use the
      Work (including but not limited to damages for loss of goodwill,
      work stoppage, computer failure or malfunction, or any and all
      other commercial damages or losses), even if such Contributor
      has been advised of the possibility of such damages.

   9. Accepting Warranty or Additional Liability. While redistributing
      the Work or Derivative Works thereof, You may choose to offer,
      and charge a fee for, acceptance of support, warranty, indemnity,
      or other liability obligations and/or rights consistent with this
      License. However, in accepting such obligations, You may act only
      on Your own behalf and on Your sole responsibility, not on behalf
      of any other Contributor, and only if You agree to indemnify,
      defend, and hold each Contributor harmless for any liability
      incurred by, or claims asserted against, such Contributor by reason
      of your accepting any such warranty or additional liability.

   END OF TERMS AND CONDITIONS

   APPENDIX: How to apply the Apache License to your work.

      To apply the Apache License to your work, attach the following
      boilerplate notice, with the fields enclosed by brackets "[]"
      replaced with your own identifying information. (Don't include
      the brackets!)  The text should be enclosed in the appropriate
      comment syntax for the file format. We also recommend that a
      file or class name and description of purpose be included on the
      same "printed page" as the copyright notice for easier
      identification within third-party archives.

   Copyright [yyyy] [name of copyright owner]

   Licensed under the Apache License, Version 2.0 (the "License");
   you may not use this file except in compliance with the License.
   You may obtain a copy of the License at

       http://www.apache.org/licenses/LICENSE-2.0

   Unless required by applicable law or agreed to in writing, software
   distributed under the License is distributed on an "AS IS" BASIS,
   WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
   See the License for the specific language governing permissions and
   limitations under the License.
```

### QRCoder

```text
The MIT License (MIT)

Copyright (c) 2013-2025 Raffael Herrmann
Copyright (c) 2024-2025 Shane Krueger

Permission is hereby granted, free of charge, to any person obtaining a copy of
this software and associated documentation files (the "Software"), to deal in
the Software without restriction, including without limitation the rights to
use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of
the Software, and to permit persons to whom the Software is furnished to do so,
subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS
FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR
COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER
IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN
CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
```

### SkiaSharp, SkiaSharp.NativeAssets.Linux.NoDependencies

```text
Copyright (c) 2015-2016 Xamarin, Inc.
Copyright (c) 2017-2018 Microsoft Corporation.

Permission is hereby granted, free of charge, to any person obtaining a copy of
this software and associated documentation files (the "Software"), to deal in
the Software without restriction, including without limitation the rights to
use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of
the Software, and to permit persons to whom the Software is furnished to do so,
subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS
FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR
COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER
IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN
CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
```
