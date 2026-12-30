Staff with the `players.view` permission, the one `account()` checks, see every character on an account with `+alts <name>`, hidden ones marked and each one's group shown, whatever the account chose. The footer names the account.

The choices are kept on the Alts Store, inside the Alts object in the master room, by account: `` ACCOUNT`<key>`PUBLIC ``, `` ACCOUNT`<key>`HIDDEN`<character> `` and `` ACCOUNT`<key>`GROUP`<character> ``, where `<key>` is `NODE_ACCOUNTS_<n>` for the `#acct:<n>` that `account()` returns.
