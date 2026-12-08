<!-- help-article
{
  "corpus": "help",
  "id": "config-wiki-command",
  "lookup": "@config wiki",
  "aliases": [],
  "sections": []
}
-->
# @config wiki

Options for the web portal's wiki.

- `wiki_default_locale=<string>`: The locale a wiki page falls back to when it has no translation for the reader's locale. A language tag such as `en`, `fr` or `pt-BR`; `en` by default. A tag that is not one is refused.
- `wiki_home_title=<string>`: The title on the wiki home's banner, one line of at most 80 characters. Empty shows the portal's own title.
- `wiki_home_tagline=<string>`: The line under that title, at most 200 characters. Empty shows the portal's own line.
- `wiki_home_image=<string>`: The wide picture behind that title: a media upload (`/api/wiki-assets/...`) or an http(s) address. Empty shows `portal_banner`, else the wiki home page's first picture.

::: seealso
- [wiki]
:::
