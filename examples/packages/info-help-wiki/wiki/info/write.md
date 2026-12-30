`+info/write <file>`, `+pinfo/write <file>` and `+journal/write <title>` take the text a line at a time, for something too long to type on one line.

- Each line you type is added to the text. An empty line keeps a gap between paragraphs.
- `.undo` on a line by itself drops the last line.
- `.done` on a line by itself saves it.
- `@input/cancel` throws it away.

While you write, nothing you type runs as a command. After an hour, what you wrote is saved as if you had typed `.done`. Saving checks everything the one-line command checks, so a file staff locked in the meantime is not changed.

```
> +journal/write The night market
Writing a journal entry called The night market. ...
> Wren went down to the docks after dark.
> 
> Nobody followed. She was sure of it.
> .done
[INFO] Done: Journal entry 3, The night market, is written. ...
```
