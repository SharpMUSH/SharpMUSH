Staff with the `players.view` permission, the one `account()` checks, see every character on an account with `+alts <name>`, hidden ones marked and each one's group shown, whatever the account chose. The footer names the account.

`+config alts/show-lock` is a lock that says which characters public lists show. By default it is `role^approved|perm^players.view`: approved characters, and staff. A character that fails it is marked `not shown` for its owner and staff, and nobody else sees it on a list. The same lists decide whom `+watch/alts` follows.

- `+config alts/show-lock=#true` shows every character.
- `+config alts/show-lock=role^approved` shows approved characters only.
- `+config/reset alts/show-lock` goes back to the default.

The choices are kept on the Alts Store, inside the Alts object in the master room, by account: `` ACCOUNT`<key>`PUBLIC ``, `` ACCOUNT`<key>`HIDDEN`<character> `` and `` ACCOUNT`<key>`GROUP`<character> ``, where `<key>` is `NODE_ACCOUNTS_<n>` for the `#acct:<n>` that `account()` returns.
