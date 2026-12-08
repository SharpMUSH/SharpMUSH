<!-- help-article
{
  "corpus": "help",
  "id": "include-command",
  "lookup": "@include",
  "since": "0.9.0",
  "aliases": [],
  "sections": [
    {"id": "example", "heading": "Example", "lookup": "@include example"},
    {"id": "arguments", "heading": "Arguments and nesting", "lookup": "@include arguments and nesting"},
    {
      "id": "include-switches",
      "heading": "Include switches",
      "lookup": "@include switches"
    },
    {
      "id": "attribute-pipelines",
      "heading": "Attribute pipelines",
      "lookup": "@include attribute pipelines",
      "aliases": [
        "@include/chain"
      ]
    },
    {"id": "pipeline-example", "heading": "Pipeline example", "lookup": "@include pipeline example"}
  ],
  "redirects": {
    "@include2": "@include switches",
    "@include3": "@include attribute pipelines"
  }
}
-->
# @include

`@include[/<switches>] <object>/<attribute>[=<arg1>,<arg2>,...]`<br>
`@include/args[/<switches>] <object>/<attribute>=<name>,<value>[,<name>,<value>...]`

@include inserts the contents of the attribute provided into the action list in-place, without adding a new queue entry. It is useful to avoid having to copy the same code into multiple commands. The attribute to be included must be visible to the enactor.

`@include` outputs what the last command it ran output. See [command output].

- [@include example]: shared checks, and attributes that are also $-commands
- [@include arguments and nesting]: %0-%9 in the included actions, and the nesting limit
- [@include switches]: `/args`, `/chain`, `/nobreak`, `/localize` and `/clearregs`
- [@include attribute pipelines]: several attributes in sequence with `/chain`
- [@include pipeline example]: a command validated by a three-step chain

## Example

```sharp
&CHECKS me=@assert [orflags(%#,Wr)]; @break [gt(words(lwho()),%0)]
&CMD1 me=$cmd *: @include me/CHECKS; @pemit %#=You passed.
&CMD2 me=$othercmd *: @include me/CHECKS; @@ Do something else...
```

When including attribute contents, @include ignores any ^...: or $...: at the start, so the CHECKS attribute above could also be written like this, to allow for "unit testing":
```sharp
&CHECKS me=$testchk *: @assert [orflags(%#,Wr)]; @break [gt(words(lwho()),%0)]
```

## Arguments and nesting

The including environment (%0-%9) is available to the included actions. If arguments are provided to @include, they are substituted for the environment's %0, %1, etc. while the included action list is running. The environment is then restored after the @include.

In-place action lists (those run by @include, @trigger, @force, @switch/inplace, @dolist/inplace and the like) nest at most 50 deep within one queue entry. A list nested any deeper is skipped without a message, and the list that included it carries on with its next command. An attribute that includes itself therefore runs 50 times.

## Include switches

@include takes the following switches to alter its behaviour:
- /args: The arguments are `<name>,<value>` pairs, read in the included actions as `%<name>` (see [uargs()]). Each supplied value also replaces its numbered slot, starting at %0. Untouched inherited slots stay available, including with /chain. This replaces the previous names-only overlay. hasarg(name,supplied) reports only this include's supplied keys; hasarg(name) also sees inherited keys.
- /chain: Include several attributes in sequence, as a pipeline. See [@include attribute pipelines].
- /nobreak: Prevents an @break/@assert in the included attribute from breaking the including action list.
- /localize: Saves all q-registers before including the attribute, and restores them after including the attribute.
- /clearregs: Clears all q-registers before including the attribute.


::: seealso
- [@include attribute pipelines]
- [@trigger]
- [u()]
- [@break]
:::

## Attribute pipelines

`@include/chain[/<switches>] <object>/<attribute> [<object>/<attribute> ...][=<arg0>[, <arg1>, ...]]`

The /chain switch turns @include into a pipeline. Instead of a single attribute, it takes a space-separated list of `<object>/<attribute>` targets and includes each in turn, left to right, in-place (no new queue entries). It is meant for splitting a command into a sequence of small, single-purpose steps that hand off to one another.

Three things set a chain apart from writing several separate @includes:
- **The same arguments reach every link.** Any `<arg0>, <arg1>, ...` given after the `=` are passed as %0, %1, ... to *each* attribute in the chain, not just the first.
- **The links share q-registers.** A value stored with setq() (readable as `%q<name>`) in one link is visible to the next. This is how a chain passes results from one step to the next.
- **The chain short-circuits on @break.** Each link runs until one calls @break (or a failing @assert); the remaining links are then skipped. This lets an early step reject bad input and stop the pipeline cleanly.

The /nobreak, /localize and /clearregs switches behave as they do for a single @include. /nobreak confines an @break/@assert to the link it fires in, so instead of short-circuiting, the chain simply continues to the next link. /localize and /clearregs save and restore, or clear, the q-registers around the whole chain; within the chain the links still share registers.

## Pipeline example

A `+set <number>` command that validates its input through a three-step chain:
```sharp
&CMD`SET obj=$+set *: @include/chain me/INC`VALIDATE me/INC`RANGE me/INC`APPLY=%0
&INC`VALIDATE obj=@assert isnum(%0)=@pemit %#=That is not a number.; think setq(n, %0)
&INC`RANGE obj=@assert lte(%q<n>, 100)=@pemit %#=The maximum is 100.
&INC`APPLY obj=@pemit %#=Accepted: %q<n>.
```

`+set 40` walks all three links: VALIDATE confirms `40` is a number and stores it in `%q<n>`; RANGE reads `%q<n>` and confirms it is at most 100; APPLY reads `%q<n>` and reports it back.

`+set high` stops at the first link: VALIDATE's @assert fails, so it @pemits the error and @breaks; RANGE and APPLY never run.


::: seealso
- [@include]
- [@include switches]
- [@break]
- [@dolist]
- [@trigger]
:::
