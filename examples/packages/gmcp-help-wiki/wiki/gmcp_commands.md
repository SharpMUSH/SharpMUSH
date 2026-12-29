A MUD client such as **Mudlet** can show the commands you are likely to want next as buttons, and complete what you type, from the GMCP **Char.Commands** package. When you connect, your client is sent:

- **Char.Commands.List**: the commands your context puts first, as the command palette and `context(me)` show them. Each has a label, the command line, whether it is ready to send and whether it is urgent. It is sent again whenever your context changes: you use a system's command, or code pushes or drops a context.
- **Char.Commands.Words**: the commands you may run, and the first words of the game's own commands, such as `+join`, for your client to complete a word from.

A command that is not ready still needs something from you, such as a name: your client puts it on your command line instead of sending it.

Your client can ask for both again by sending `Char.Commands.Get`.

A client that lists GMCP modules when it connects is sent these only when it listed `Char`. Mudlet does.

Staff turn the module off with `+config gmcp/modules`.

**See also:** [[gmcp char|help:gmcp.gmcp_char]]
