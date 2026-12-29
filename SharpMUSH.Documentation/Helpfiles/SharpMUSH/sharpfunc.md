# Attribute Functions
  These functions can access or alter information stored in attributes on objects.

|                       |                       |                       |                       |
|-----------------------|-----------------------|-----------------------|-----------------------|
| [APOSS()]             | [ATTRIB_SET#()]       | [ATTRIB_SET()]        | [ATTRWATCH()]         |
| [CACHE()]             | [DEFAULT()]           | [EDEFAULT()]          | [EVAL()]              |
| [FLAGS()]             | [GET()]               | [GREP()]              | [GREPI()]             |
| [HASARG()]            | [HASATTR()]           | [HASATTRP()]          | [HASATTRVAL()]        |
| [HASFLAG()]           | [INDEXED()]           | [LATTR()]             | [LATTRCMDS()]         |
| [LCMDS()]             | [LFLAGS()]            | [MEMO()]              | [NATTR()]             |
| [OBJ()]               | [OWNER()]             | [PFUN()]              | [POSS()]              |
| [REGLATTR()]          | [REGREP()]            | [REGREPI()]           | [REGXATTR()]          |
| [SET()]               | [STREVAL()]           | [SUBJ()]              | [SYNTAXDIAGNOSTICS()] |
| [TOGGLE()]            | [U()]                 | [U2()]                | [U2DEFAULT()]         |
| [U2LDEFAULT()]        | [U2LOCAL()]           | [UARGS()]             | [UDEFAULT()]          |
| [UEVAL()]             | [UFUN()]              | [ULAMBDA()]           | [ULDEFAULT()]         |
| [ULOCAL()]            | [V()]                 | [WILDGREP()]          | [WILDGREPI()]         |
| [XATTR()]             | [XGET()]              | [ZFUN()]              | [ZFUN2()]             |
| [ZFUN2DEFAULT()]      | [ZFUN2LDEFAULT()]     | [ZFUN2LOCAL()]        | [ZFUNDEFAULT()]       |
| [ZFUNEVAL()]          | [ZFUNLDEFAULT()]      | [ZFUNLOCAL()]         |                       |

::: seealso
- [attributes]
- [NON-STANDARD ATTRIBUTES]
:::
# Bitwise Functions
  These functions treat integers as a sequence of binary bits (either 0 or 1) and manipulate them.

  For example, 2 is represented as '0010' and 4 as '0100'. If these two numbers are bitwise-or'ed together with BOR(), the result is 6, or (in binary) '0110'. These functions are useful for storing small lists of toggle (Yes/No) options efficiently.

|              |              |              |              |
|--------------|--------------|--------------|--------------|
| [BAND()]     | [BASECONV()] | [BNAND()]    | [BNOT()]     |
| [BOR()]      | [BXOR()]     | [LBAND()]    | [LBOR()]     |
| [LBXOR()]    | [MASK()]     | [PACK()]     | [SHL()]      |
| [SHR()]      | [TOBIN()]    | [UNPACK()]   |              |

# Boolean Functions
  Boolean functions all return 0 or 1 as an answer.

  Your MUSH may be configured to use traditional SharpMUSH booleans, in which case non-zero numbers, non-negative db#'s, and strings are all considered "true" when passed to these functions. Alternatively, your MUSH may be using TinyMUSH 2.2 booleans, in which case only non-zero numbers are "true". Check @config tiny_booleans.

|              |              |              |              |
|--------------|--------------|--------------|--------------|
| [AND()]      | [ANDBOOL()]  | [CAND()]     | [CANDBOOL()] |
| [COR()]      | [CORBOOL()]  | [EQ()]       | [GT()]       |
| [GTE()]      | [LAND()]     | [LNOR()]     | [LOR()]      |
| [LT()]       | [LTE()]      | [LXNOR()]    | [LXOR()]     |
| [NAND()]     | [NEQ()]      | [NOR()]      | [NOT()]      |
| [OR()]       | [ORBOOL()]   | [T()]        | [XOR()]      |

::: seealso
- [boolean values]
- [@config]
:::
# Communication Functions
  Communication functions are side-effect functions that send a message to an object or objects. [PAGERECALL()] and [PAGECONVERSATIONS()] are the exception: they read your own page log and send nothing (SharpMUSH extensions).

|                       |                       |                       |                       |
|-----------------------|-----------------------|-----------------------|-----------------------|
| [CEMIT()]             | [EMIT()]              | [LEMIT()]             | [MESSAGE()]           |
| [NSEMIT()]            | [NSLEMIT()]           | [NSOEMIT()]           | [NSPEMIT()]           |
| [NSPROMPT()]          | [NSREMIT()]           | [NSZEMIT()]           | [OEMIT()]             |
| [PAGECONVERSATIONS()] | [PAGERECALL()]        | [PEMIT()]             | [PROMPT()]            |
| [REMIT()]             | [ZEMIT()]             |                       |                       |

::: seealso
- [channel functions]
- [Mail Functions]
:::

# Connection Functions
  Connection functions return information about the connections open on a game, or about specific connections.

|                  |                  |                  |                  |
|------------------|------------------|------------------|------------------|
| [ADDRLOG()]      | [CLIENTZONE()]   | [CLOAK()]        | [CMDS()]         |
| [COLORDEPTH()]   | [CONN()]         | [CONNLAST()]     | [CONNLEFT()]     |
| [CONNLOG()]      | [CONNMAX()]      | [CONNNUM()]      | [CONNRECORD()]   |
| [CONNTOTAL()]    | [DOING()]        | [GMCPSUPPORTS()] | [HEIGHT()]       |
| [HIDDEN()]       | [HOST()]         | [IDLE()]         | [IPADDR()]       |
| [LOOKUP_SITE()]  | [LPORTS()]       | [LWHO()]         | [LWHOID()]       |
| [MWHO()]         | [MWHOID()]       | [NMWHO()]        | [NWHO()]         |
| [PLAYER()]       | [PORTS()]        | [PUEBLO()]       | [RECV()]         |
| [SENT()]         | [SSL()]          | [TERMINFO()]     | [TOTCMDS()]      |
| [WIDTH()]        | [XMWHO()]        | [XMWHOID()]      | [XWHO()]         |
| [XWHOID()]       | [ZMWHO()]        | [ZWHO()]         |                  |

# Dbref Functions
  Dbref functions return a dbref or list of dbrefs related to some value on an object.

|                   |                   |                   |                   |
|-------------------|-------------------|-------------------|-------------------|
| [CHILDREN()]      | [CON()]           | [ENTRANCES()]     | [EXIT()]          |
| [EXITMAP()]       | [FOLLOWERS()]     | [FOLLOWING()]     | [HOME()]          |
| [INZONE()]        | [LCON()]          | [LEXITS()]        | [LOC()]           |
| [LOCATE()]        | [LPARENT()]       | [LPLAYERS()]      | [LROOMS()]        |
| [LSEARCH()]       | [LTHINGS()]       | [LVCON()]         | [LVEXITS()]       |
| [LVPLAYERS()]     | [LVTHINGS()]      | [LZONE()]         | [NAMELIST()]      |
| [NCON()]          | [NEXITS()]        | [NEXT()]          | [NEXTDBREF()]     |
| [NPLAYERS()]      | [NTHINGS()]       | [NUM()]           | [OWNER()]         |
| [PARENT()]        | [PARENTS()]       | [PFIND()]         | [PMATCH()]        |
| [RLOC()]          | [RNUM()]          | [ROOM()]          | [SEARCHNG()]      |
| [SEARCHNGOBJID()] | [SEARCHOBJID()]   | [WHERE()]         | [XCON()]          |
| [XEXITS()]        | [XPLAYERS()]      | [XTHINGS()]       | [ZCHILDREN()]     |
| [ZEXITS()]        | [ZFIND()]         | [ZLCON()]         | [ZONE()]          |
| [ZONECMD()]       | [ZROOMS()]        | [ZSEARCH()]       | [ZSEARCHOBJID()]  |
| [ZTHINGS()]       |                   |                   |                   |

::: seealso
- [database]
- [Information functions]
:::
# Information Functions
  Information functions return values related to objects or the game.

|                  |                  |                  |                  |
|------------------|------------------|------------------|------------------|
| [ACCNAME()]      | [ACCOUNT()]      | [ACCOUNTCHARS()] | [ACTIVITY()]     |
| [ALIAS()]        | [ANDFLAGS()]     | [ANDLFLAGS()]    | [ANDLPOWERS()]   |
| [BITTYPE()]      | [CANSEE()]       | [CHKREALITY()]   | [CONFIG()]       |
| [CONTEXT()]      | [CONTROLS()]     | [CSECS()]        | [CTIME()]        |
| [DOWNMOTD()]     | [ELOCK()]        | [ERROR()]        | [FINDABLE()]     |
| [FLAGS()]        | [FULLALIAS()]    | [FULLMOTD()]     | [FULLNAME()]     |
| [GETPIDS()]      | [GLOBALROOM()]   | [HASATTR()]      | [HASATTRP()]     |
| [HASDEPOWER()]   | [HASFLAG()]      | [HASPOWER()]     | [HASQUOTA()]     |
| [HASROLE()]      | [HASRXLEVEL()]   | [HASTOGGLE()]    | [HASTXLEVEL()]   |
| [HASTYPE()]      | [IDS()]          | [IDSCAN()]       | [INAME()]        |
| [ISAPPROVED()]   | [ISTAG()]        | [LASTCREATE()]   | [LDEPOWERS()]    |
| [LFLAGS()]       | [LISTCOMMANDS()] | [LISTFLAGS()]    | [LISTRLEVELS()]  |
| [LISTTAGS()]     | [LISTTOGGLES()]  | [LIVEWIRE()]     | [LLOCKFLAGS()]   |
| [LOCK()]         | [LOCKCHECK()]    | [LOCKDECODE()]   | [LOCKENCODE()]   |
| [LOCKFLAGS()]    | [LOCKOWNER()]    | [LOCKS()]        | [LPIDS()]        |
| [LSTATS()]       | [LTOGGLES()]     | [MAPDRAW()]      | [MAPIMAGE()]     |
| [MAPINFO()]      | [MONEY()]        | [MONIKER()]      | [MOTD()]         |
| [MSECS()]        | [MTIME()]        | [MUDNAME()]      | [MUDURL()]       |
| [NAME()]         | [NATTR()]        | [NEARBY()]       | [OBJID()]        |
| [OBJMEM()]       | [ORFLAGS()]      | [ORLFLAGS()]     | [ORLPOWERS()]    |
| [PERMISSION()]   | [PID()]          | [PIDINFO()]      | [PLAYERMEM()]    |
| [PLAYMEM()]      | [POLL()]         | [POWERS()]       | [QUOTA()]        |
| [RESTARTS()]     | [ROLES()]        | [RXDESC()]       | [RXLEVEL()]      |
| [SIZE()]         | [TAGMATCH()]     | [TAGREF()]       | [THROTTLE()]     |
| [TXLEVEL()]      | [TYPE()]         | [VATTRCNT()]     | [VERSION()]      |
| [VISIBLE()]      | [WIZMOTD()]      |                  |                  |

::: seealso
- [Dbref functions]
:::

# List Functions
  List functions take at least one list of elements and return transformed lists or one or more members of those lists. Most of these functions can take an arbitrary `<delimiter>` argument to specify what delimits list elements; if none is provided, a space is used by default.

|                 |                 |                 |                 |
|-----------------|-----------------|-----------------|-----------------|
| [AINDEX()]      | [BUTLAST()]     | [CAPLIST()]     | [CHAIN()]       |
| [CHOOSE()]      | [CITER()]       | [DELEXTRACT()]  | [ELEMENTS()]    |
| [EVERY()]       | [EXTRACT()]     | [FILTER()]      | [FILTERBOOL()]  |
| [FILTERQ()]     | [FIRST()]       | [FOLD()]        | [GRAB()]        |
| [GRABALL()]     | [INDEX()]       | [INF()]         | [ITEMIZE()]     |
| [ITEMS()]       | [ITER()]        | [JITER()]       | [KEEPFLAGS()]   |
| [KEEPTYPE()]    | [LAST()]        | [LCAT()]        | [LDELETE()]     |
| [LEDIT()]       | [LINSERT()]     | [LISTDIFF()]    | [LISTINTER()]   |
| [LISTSET()]     | [LISTUNION()]   | [LOCKFILTER()]  | [LREPLACE()]    |
| [LREST()]       | [MAP()]         | [MATCH()]       | [MATCHALL()]    |
| [MEMBER()]      | [MIX()]         | [MUNGE()]       | [NAMEGRAB()]    |
| [NAMEGRABALL()] | [NSITER()]      | [NUMMEMBER()]   | [RANDEXTRACT()] |
| [RANDWORD()]    | [REMFLAGS()]    | [REMOVE()]      | [REMTYPE()]     |
| [REST()]        | [REVWORDS()]    | [SETDIFF()]     | [SETINTER()]    |
| [SETSYMDIFF()]  | [SETUNION()]    | [SHUFFLE()]     | [SOME()]        |
| [SORT()]        | [SORTBY()]      | [SORTKEY()]     | [SPLICE()]      |
| [STEP()]        | [STEPARGS()]    | [TABLE()]       | [TOTMEMBER()]   |
| [UNIQUE()]      | [WHILE()]       | [WORDPOS()]     | [WORDS()]       |
| [WRAPCOLUMNS()] |                 |                 |                 |

  For trees and graphs, see [GRAPH FUNCTIONS]: [GRAPH_REACH()], [GRAPH_PATH()], [GRAPH_FOLD()] and [GRAPH_COMPONENTS()].

::: seealso
- [LISTS]
:::

# Math Functions
  Math functions take one or more floating point numbers and return a numeric value.

|                |                |                |                |
|----------------|----------------|----------------|----------------|
| [ABS()]        | [ACOS()]       | [ADD()]        | [ASIN()]       |
| [ATAN()]       | [ATAN2()]      | [BETWEEN()]    | [BOUND()]      |
| [CEIL()]       | [COS()]        | [COSH()]       | [CTU()]        |
| [DIST2D()]     | [DIST3D()]     | [DISTRIBUTE()] | [E()]          |
| [EXP()]        | [FBETWEEN()]   | [FDIV()]       | [FLOOR()]      |
| [FMOD()]       | [FRACTION()]   | [LADD()]       | [LAVG()]       |
| [LDIV()]       | [LIMATH()]     | [LMATH()]      | [LMAX()]       |
| [LMIN()]       | [LMUL()]       | [LN()]         | [LOG()]        |
| [LRAND()]      | [LSUB()]       | [MAX()]        | [MEAN()]       |
| [MEDIAN()]     | [MIN()]        | [MUL()]        | [PI()]         |
| [POWER()]      | [ROMAN()]      | [ROOT()]       | [ROUND()]      |
| [SIGN()]       | [SIN()]        | [SINH()]       | [SQRT()]       |
| [STDDEV()]     | [SUB()]        | [TAN()]        | [TANH()]       |
| [TRUNC()]      | [VAL()]        |                |                |

  These functions operate only on integers (if passed floating point numbers, they will return an error or misbehave):

|               |               |               |               |
|---------------|---------------|---------------|---------------|
| [DEC()]       | [DIV()]       | [FLOORDIV()]  | [INC()]       |
| [MOD()]       | [REMAINDER()] |               |               |


  Math functions are affected by a number of @config options, including the TinyMUSH compatability options null_eq_zero and tiny_math.


::: seealso
- [Vector functions]
:::
# Vector Functions
  These functions operate on n-dimensional vectors. A vector is a delimiter-separated list of numbers (space-separated, by default):

|            |            |            |            |
|------------|------------|------------|------------|
| [VADD()]   | [VCROSS()] | [VDIM()]   | [VDOT()]   |
| [VMAG()]   | [VMAX()]   | [VMIN()]   | [VMUL()]   |
| [VSUB()]   | [VUNIT()]  |            |            |



::: seealso
- [Math functions]
:::

# Regular Expression Functions
  These functions take a regular expression (regexp, or re) and match it against assorted things.

|                  |                  |                  |                  |
|------------------|------------------|------------------|------------------|
| [REGEDIT()]      | [REGEDITALL()]   | [REGEDITALLI()]  | [REGEDITI()]     |
| [REGLATTR()]     | [REGLATTRI()]    | [REGLATTRP()]    | [REGLMATCH()]    |
| [REGMATCH()]     | [REGMATCHI()]    | [REGNATTR()]     | [REGNATTRI()]    |
| [REGNATTRP()]    | [REGRAB()]       | [REGRABALL()]    | [REGRABALLI()]   |
| [REGRABI()]      | [REGREP()]       | [REGREPI()]      | [REGREPLACE()]   |
| [REGXATTR()]     | [REGXATTRP()]    | [RESWITCH()]     | [RESWITCHALL()]  |
| [RESWITCHALLI()] | [RESWITCHI()]    |                  |                  |

::: seealso
- [String functions]
- [regexp]
:::

# SQL Functions
  These functions perform queries or other operations on an SQL database to which the MUSH is connected, if SQL support is available and enabled.

|               |               |               |               |
|---------------|---------------|---------------|---------------|
| [MAPSQL()]    | [SQL()]       | [SQLESCAPE()] |               |


# String Functions
  These functions return part of a string, a changed copy, or a fact about it. Layout the portal draws is in [LAYOUT FUNCTIONS].

|                          |                          |                          |                          |
|--------------------------|--------------------------|--------------------------|--------------------------|
| [ACCENT()]               | [AFTER()]                | [ALIGN()]                | [ALPHAMAX()]             |
| [ALPHAMIN()]             | [ART()]                  | [BEFORE()]               | [BRACKETS()]             |
| [CAPSTR()]               | [CASE()]                 | [CASEALL()]              | [CAT()]                  |
| [CENTER()]               | [CHR()]                  | [COLUMNS()]              | [COMP()]                 |
| [COND()]                 | [CONDALL()]              | [CPAD()]                 | [CRC32()]                |
| [CREPLACE()]             | [DECODE64()]             | [DECOMPOSE()]            | [DECOMPOSEWEB()]         |
| [DECRYPT()]              | [DIGEST()]               | [DISPLAYWIDTH()]         | [EDIT()]                 |
| [ELEMENTPOS()]           | [ENCODE64()]             | [ENCRYPT()]              | [ESCAPE()]               |
| [ESCAPEX()]              | [FLIP()]                 | [FOREACH()]              | [FORMDECODE()]           |
| [FORMQ()]                | [GRAPHEMECOUNT()]        | [GRAPHEMES()]            | [HMAC()]                 |
| [IF()]                   | [IFELSE()]               | [LCSTR()]                | [LEFT()]                 |
| [LIT()]                  | [LJUST()]                | [LPAD()]                 | [LPOS()]                 |
| [MERGE()]                | [MID()]                  | [ORD()]                  | [ORDINAL()]              |
| [PARENMATCH()]           | [PARENSTR()]             | [PARSESTR()]             | [POS()]                  |
| [PRINTF()]               | [RANDPOS()]              | [REGEDIT()]              | [REGMATCH()]             |
| [RENDER()]               | [RENDERMARKDOWN()]       | [RENDERMARKDOWNCUSTOM()] | [RENDERPLAYERS()]        |
| [REPEAT()]               | [RIGHT()]                | [RJUST()]                | [RPAD()]                 |
| [SCRAMBLE()]             | [SECURE()]               | [SETQMATCH()]            | [SHA0()]                 |
| [SHA1()]                 | [SPACE()]                | [SPELLNUM()]             | [SQUISH()]               |
| [STANDIN()]              | [STRALLOF()]             | [STRCAT()]               | [STRDELETE()]            |
| [STRDISTANCE()]          | [STRFIRSTOF()]           | [STRINSERT()]            | [STRIP()]                |
| [STRIPACCENTS()]         | [STRIPANSI()]            | [STRLEN()]               | [STRLENRAW()]            |
| [STRMATCH()]             | [STRMEM()]               | [STRREPLACE()]           | [SWITCH()]               |
| [TR()]                   | [TRANSLATE()]            | [TRIM()]                 | [UCSTR()]                |
| [UNMARK()]               | [URLDECODE()]            | [URLENCODE()]            | [WRAP()]                 |

::: seealso
- [STRINGS]
- [LAYOUT FUNCTIONS]
:::
# Time Functions
  These functions return times or format times.

|                 |                 |                 |                 |
|-----------------|-----------------|-----------------|-----------------|
| [CONVSECS()]    | [CONVTIME()]    | [CONVUTCSECS()] | [CONVUTCTIME()] |
| [CTIME()]       | [DATEPARSE()]   | [DIGITTIME()]   | [ETIME()]       |
| [ETIMEFMT()]    | [EXPTIME()]     | [ISDAYLIGHT()]  | [MOON()]        |
| [MTIME()]       | [RESTARTSECS()] | [RESTARTTIME()] | [SECS()]        |
| [SINGLETIME()]  | [STARTTIME()]   | [STRINGSECS()]  | [TIME()]        |
| [TIMECALC()]    | [TIMEFMT()]     | [TIMEOFDAY()]   | [TIMESTRING()]  |
| [TIMEZONE()]    | [UPTIME()]      | [UTCTIME()]     | [WRITETIME()]   |

::: seealso
- [timezones]
:::
# Utility Functions
  These functions don't quite fit into any other category.

|                    |                    |                    |                    |
|--------------------|--------------------|--------------------|--------------------|
| [@@()]             | [ALLOF()]          | [ANDCHR()]         | [ANSI()]           |
| [ATRLOCK()]        | [BEEP()]           | [BENCHMARK()]      | [BYPASS()]         |
| [CHECKPASS()]      | [CLONE()]          | [CMDLINK()]        | [COLORS()]         |
| [CREATE()]         | [DESTROY()]        | [DIE()]            | [DIG()]            |
| [ENDTAG()]         | [FIRSTOF()]        | [FN()]             | [FUNCTIONS()]      |
| [HTML()]           | [IBREAK()]         | [ILEV()]           | [INUM()]           |
| [ISALNUM()]        | [ISALPHA()]        | [ISDBREF()]        | [ISDIGIT()]        |
| [ISINT()]          | [ISLOWER()]        | [ISNUM()]          | [ISOBJID()]        |
| [ISPUNCT()]        | [ISRAT()]          | [ISREGEXP()]       | [ISSPACE()]        |
| [ISUPPER()]        | [ISWORD()]         | [ISXDIGIT()]       | [ITEXT()]          |
| [LETQ()]           | [LINK()]           | [LIST()]           | [LISTQ()]          |
| [LNUM()]           | [LOCALIZE()]       | [LSET()]           | [MOVE()]           |
| [NAMEQ()]          | [NAMEQM()]         | [NULL()]           | [NUMPOS()]         |
| [NUMVERSION()]     | [OBJEVAL()]        | [OBJEVALS()]       | [OFPARSE()]        |
| [OPEN()]           | [PCREATE()]        | [POSE()]           | [PRIVATIZE()]      |
| [PUSHREGS()]       | [R()]              | [RAND()]           | [REGISTERS()]      |
| [RESTRICTEDEXPR()] | [ROLL()]           | [ROLLINFO()]       | [S()]              |
| [SANDBOX()]        | [SCAN()]           | [SECUREX()]        | [SET()]            |
| [SETQ()]           | [SETQM()]          | [SETR()]           | [SETRM()]          |
| [SLEV()]           | [SOUNDEX()]        | [SOUNDSLIKE()]     | [SPEAK()]          |
| [STEXT()]          | [STOPEVENT()]      | [STR()]            | [STRFUNC()]        |
| [SUBEVAL()]        | [SUCCESSES()]      | [SUGGEST()]        | [TAG()]            |
| [TAGWRAP()]        | [TEL()]            | [TESTLOCK()]       | [TEXTENTRIES()]    |
| [TEXTFILE()]       | [TOTPOS()]         | [TRACE()]          | [TRIGGER()]        |
| [UNSETQ()]         | [UPTIME()]         | [URL_UNESCAPE()]   | [VALID()]          |
| [VERB()]           | [WIPE()]           |                    |                    |

# Wiki Functions
  Wiki functions read the shared wiki: the same pages the web portal serves.

|                  |                  |                  |                  |
|------------------|------------------|------------------|------------------|
| [WIKI()]         | [WIKICATEGORY()] | [WIKILIST()]     | [WIKIRECENT()]   |
| [WIKISEARCH()]   | [WIKIACCESS()]   | [WIKIFACT()]     | [WIKIQUERY()]    |
| [WIKIMEMBERS()]  | [WIKIMEMBER()]   |                  |                  |

::: seealso
- [wiki]
:::

# @@()
# null()
<!-- since: 0.9.0 -->
`@@(<expression>)`<br>
`null(<expression>[, ... , <expression>])`

  The @@() function does nothing and returns nothing. It does not evaluate its argument. It could be used for commenting, perhaps.

  The null() function is similar, but does evaluate its argument(s), so side-effects can occur within a null(). Useful for eating the output of functions when you don't use that output.

::: seealso
- [@@]
:::

# abs()
<!-- since: 0.9.0 -->
`abs(<number>)`

  Returns the absolute value of a number.

  Examples:
```sharp
say abs(-4)
You say, "4"
```

```sharp
> say abs(2)
You say, "2"
```

::: seealso
- [SIGN()]
:::

# account()
<!-- since: 0.9.0 -->
`account(<player>[, <field>])`

  Returns the account `<player>` is linked to, or nothing when it is on no account. `<field>` is `ref` (the default), the account's `#acct:<key>`, which never changes, is what to store or compare, and holds the account's attributes (see [accounts attributes]); or `name`, the account's username.

  Asking for the ref needs the `players.view` permission, unless you are `<player>` or another character on the same account. The name is half of a login, so it always needs `players.view`. Otherwise it returns #-1 PERMISSION DENIED.

  Example:
```sharp
think account(*Ariel, name)
ariel-plays
think account(*Ariel)
#acct:3
think strmatch(account(*Ariel), account(*Brand))
1
```


::: seealso
- [ACCOUNTCHARS()]
- [accounts]
- [@account]
:::
# accountchars()
<!-- since: 0.9.0 -->
`accountchars(<player>)`

  Returns the objids of every character on the same account as `<player>`, lowest dbref first, `<player>` included. A character on no account returns only itself.

  It needs the `players.view` permission, unless you are `<player>` or another character on the same account, so a player can list their own characters.

  Example:
```sharp
think iter(accountchars(%#), name(%i0))
Ariel Brand
```


::: seealso
- [ACCOUNT()]
- [accounts]
:::
# accname()
<!-- since: 0.9.0 -->
`accname(<object>)`

  accname() returns the name of `<object>`, applying the object's<br>
  @nameaccent, if any.


::: seealso
- [NAME()]
- [FULLNAME()]
- [INAME()]
- [accents]
- [CNAME()]
:::
# acos()
<!-- since: 0.9.0 -->
`acos(<cosine>[, <angle type>])`

  Returns the angle that has the given `<cosine>` (arc-cosine), with the angle expressed in the given `<angle type>`, or radians by default.

  See [angles] for more on the `<angle type>`.


::: seealso
- [ASIN()]
- [ATAN()]
- [COS()]
- [CTU()]
- [SIN()]
- [TAN()]
- [Angles]
- [ATAN2()]
:::
# add()
<!-- since: 0.9.0 -->
`add(<number1>[, <number2>, ... , <numberN>])`

  Returns the sum of the given numbers. As in TinyMUX, a single number is returned as it is: `add(5)` is 5.


::: seealso
- [Math functions]
- [LMATH()]
- [INC()]
- [ladd()]
- [SUB()]
:::
# after()
<!-- since: 0.9.0 -->
`after(<string1>[, <string2>])`

  Returns the portion of `<string1>` that occurs after `<string2>`. If `<string2>` isn't in `<string1>`, the function returns nothing. This is case-sensitive. An empty `<string2>` is a space. Without `<string2>`, as TinyMUX takes it, the spaces at both ends of `<string1>` are trimmed first.

```sharp
think after(%b%babc def ghi)
def ghi
```

  Examples:
```sharp
> say after(foo bar baz,bar)
You say, " baz"
```
```sharp
> say after(foo bar baz,ba)
You say, "r baz"
```

::: seealso
- [BEFORE()]
- [REST()]
- [LAST()]
- [STR()]
:::
# allof()
<!-- since: 0.9.0 -->
`allof(<expr>[, ... , <exprN>], <osep>)`<br>
`allof(<expr>)`

  Evaluates every `<expr>` argument (including side-effects) and returns the results of those which are true, in a list separated by `<osep>`. The output separator can be a string of any length (including an empty string; use %b for a space). With one argument, as TinyMUX takes it, that argument is the only `<expr>`.

  The meaning of true or false depends on configuration options as explained in the 'BOOLEAN VALUES' help topics.
```sharp
    > &s me=Bats are similar to Rats which are afraid of Cats
    > say allof(grab(v(s),rats),grab(v(s),mats),grab(v(s),bats),)
    You say, "RatsBats"
```

```sharp
    > say allof(#-1,#101,#2970,,#-3,0,#319,null(This Doesn't Count),|)
    You say, "#101|#2970|#319"
```

```sharp
    > say allof(foo, 0, #-1, bar, baz,)
    You say, "foobarbaz"
```

```sharp
    > say allof(foo, 0, #-1, bar, baz,%b)
    You say, "foo bar baz"
```

::: seealso
- [FIRSTOF()]
- [boolean values]
- [STRFIRSTOF()]
- [FILTER()]
- [STRALLOF()]
:::
# alphamax()
<!-- since: 0.9.0 -->
`alphamax(<word>[, ... , <wordN>])`

  Takes any number of `<word>` arguments, and returns the one which is lexicographically biggest. That is, the `<word>` would be last in alphabetical order.

  This is equivalent to ```last(sort(`<word>` ... `<wordN>`,a))```.

::: seealso
- [ALPHAMIN()]
- [MAX()]
:::
# alphamin()
<!-- since: 0.9.0 -->
`alphamin(<word>[, ... , <wordN>])`

  Takes any number of `<word>` arguments, and returns the one which is lexicographically smallest. That is, the word that would be first in alphabetical order.

  This is equivalent to first(sort(`<word>` ... `<wordN>`,a)).


::: seealso
- [ALPHAMAX()]
- [MIN()]
:::
# and()
# cand()
<!-- since: 0.9.0 -->
`and(<boolean1>[, <boolean2>, ... , <booleanN>])`<br>
`cand(<boolean1>[, <boolean2>, ... , <booleanN>])`

  These functions take any number of boolean values, and return 1 if all are true, and 0 otherwise. and() will always evaluate all its arguments (including side effects), while cand() stops evaluation after the first false argument.

  Prefer cand(): it skips work the answer no longer needs, and a later argument can rely on the earlier ones being true. Use and() only when every argument has a side effect that must run.

  As in TinyMUX, a single argument is tested on its own: `and(1)` is 1. With the `mux_logic` @config option on, each argument is tested by its leading signed integer, as TinyMUX and RhostMUSH do, so `and(1,abc)` is 0. See [compatibility config].


::: seealso
- [boolean values]
- [NAND()]
- [OR()]
- [XOR()]
- [NOT()]
- [LMATH()]
- [ANDBOOL()]
:::
# andflags()
# andlflags()
<!-- since: 0.9.0 -->
`andflags(<object>, <string of flag letters>)`<br>
`andlflags(<object>, <list of flag names>)`

  These functions return 1 if `<object>` has all of the given flags, and 0 if it does not. andflags() takes a string of single flag letters, while andlflags() takes a space-separated list of flag names. In both cases, a ! before the flag means "not flag".

  If there is a syntax error like a ! without a following flag, '#-1 INVALID FLAG' is returned. Unknown flags are treated as being not set.

  Example: Check to see if %# is set Wizard and Dark, but not Ansi.<br>
    > say andflags(%#, WD!A)<br>
    > say andlflags(%#, wizard dark !ansi)


::: seealso
- [ORFLAGS()]
- [FLAGS()]
- [LFLAGS()]
:::
# andlpowers()
<!-- since: 0.9.0 -->
`andlpowers(<object>, <list of powers>)`

  This function returns 1 if `<object>` has all the powers in a specified list, and 0 if it does not. The list is a space-separated list of power names. A '!' preceding a flag name means "not power".

  Thus, ANDLPOWERS(me, no_quota no_pay) would return 1 if I was powered no_quota and no_pay. ANDLPOWERS(me, poll !guest) would return 1 if I had the poll power but not the guest power.

  If there is a syntax error like a ! without a following flag, '#-1 INVALID POWER' is returned. Unknown powers are treated as being not set.


::: seealso
- [POWERS()]
- [ORLPOWERS()]
- [@power]
:::
# aposs()
# %a
<!-- since: 0.9.0 -->
`aposs(<object>)`

  Returns the absolute possessive pronoun - his/hers/its/theirs - for an object. The %a substitution returns the absolute possessive pronoun of the enactor.


::: seealso
- [OBJ()]
- [POSS()]
- [SUBJ()]
:::
# art()
<!-- since: 0.9.0 -->
`art(<string>)`

  This function returns the proper article, "a" or "an", based on whether or not `<string>` begins with a vowel.
# asin()
<!-- since: 0.9.0 -->
`asin(<sine>[, <angle type>])`

  Returns the angle with the given `<sine>` (arc-sine), with the angle expressed in the given `<angle type>`, or radians by default.

  See [angles] for more on the angle type.


::: seealso
- [ACOS()]
- [ATAN()]
- [COS()]
- [CTU()]
- [SIN()]
- [TAN()]
- [Angles]
- [ATAN2()]
:::
# atan()
# atan2()
<!-- since: 0.9.0 -->
`atan(<tangent>[, <angle type>])`<br>
`atan2(<number1>, <number2>[, <angle type>])`

  Returns the angle with the given `<tangent>` (arc-tangent), with the angle expressed in the given `<angle type>`, or radians by default.

  atan2(x, y) is like atan(fdiv(x, y)), except y can be 0, and the signs of both arguments are used in determining the sign of the result. It is useful in converting between cartesian and polar coordinates.

  See [angles] for more on the angle type.


::: seealso
- [ACOS()]
- [ASIN()]
- [COS()]
- [CTU()]
- [SIN()]
- [TAN()]
:::
# atrlock()
# attrlock()
<!-- since: 0.9.0 -->
`atrlock(<object>/<attrib>[, [on|off]])`

  When given a single `<object>`/`<attribute>` pair as an argument, returns 1 if the attribute is locked, 0 if unlocked, and #-1 if the attribute doesn't exist or can't be read by the function's caller.

  When given a second argument of "on" (or "off"), attempts to lock (or unlock) the specified attribute, as per @atrlock.

  A locked attribute is one which has the "locked" attribute flag, so this function is roughly equivalent to:

`hasattr(<object>/<attrib>, locked)`<br>
`set(<object>/<attribute>, [!]locked)`

  except that the attribute's owner is also changed when you lock it via atrlock().


::: seealso
- [@atrlock]
- [@atrchown]
- [HASFLAG()]
:::
# attrib_set()
<!-- since: 0.9.0 -->
`attrib_set(<object>/<attrib>[, <value>])`

  Sets or clears an attribute. With a `<value>`, it sets the attribute, without one, it clears the attribute. This is an easier-to-read replacement for the set(`<object>`, `<attrib>`:`<value>`) notation, and a less destructive replacement for wipe() that won't destroy entire attribute trees in one shot.

  If there is a second argument, then attrib_set() will create an attribute, even if the second argument is empty (in which case attrib_set() will create an empty attribute). If the empty_attrs configuration option is off, the attribute will be set to a single space. This means that attrib_set(me/foo,%0) will _always_ create an attribute.

  It also sets an account's attributes, on the `#acct:<key>` that [account()] returns, for staff with `players.moderate`.

  Example:
```sharp
think attrib_set(account(*Ariel)/XP, 12)[get(account(*Ariel)/XP)]
12
```


::: seealso
- [SET()]
- [@set]
- [ATTRIB_SET#()]
- [accounts attributes]
- [@_]
- [SETTING-ATTRIBUTES]
- [WIPE()]
:::
# attrib_set#()
<!-- since: 0.9.0 -->
`attrib_set#(<object>/<attrib>[, <value>])`

  Sets or clears an attribute exactly as [ATTRIB_SET()] does, and returns `<object>`'s name followed by the `<object>`/`<attribute>` pair it was given, rather than the empty string. Use it when the calling code wants to report what it just set. On failure it returns the same error attrib_set() would.

  This is a SharpMUSH function; PennMUSH has no attrib_set#().

  **It cannot currently be called.** The parser's function-name token does not admit `#`, so
  `attrib_set#(me/foo, bar)` is never recognised as a call and the text is returned unchanged. Use
  [ATTRIB_SET()] until that is fixed.


::: seealso
- [ATTRIB_SET()]
- [SET()]
:::
# band()
<!-- since: 0.9.0 -->
`band(<integer>[, ... , <integerN>])`

  Does a bitwise AND of all its arguments, returning the result (a number with only the bits set in every argument set in it).


::: seealso
- [Bitwise functions]
- [LMATH()]
- [LBAND()]
- [mask()]
:::
# baseconv()
<!-- since: 0.9.0 -->
`baseconv(<number>, <from base>, <to base>)`

  Converts `<number>`, which is in base `<from base>` into base `<to base>`. The bases can be between 2 (binary) and 64, inclusive.

  Numbers 36 and under use the standard numbers:

  "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ"

  All bases over 36 use base64 url string:

  "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_"

  In base 63 and base 64, - is always treated as a digit. Using base64 as a 'from' will also treat + as 62 and / as 63.
# beep()
<!-- since: 0.9.0 -->
`beep([<number>])`

  Returns `<number>` "alert" bell characters. `<number>` must be in the range 1 to 5, or, if unspecified, defaults to 1. This function may only be used by royalty and wizards.

  A bell works as a list delimiter, as in PennMUSH, for a function that keeps colour; one that takes colour off its arguments, such as `words()` or `member()`, takes the bell off too. A marked separator works in both, without a control character; see [list separators].

```sharp
think extract(a[beep()]b[beep()]c,2,1,beep())
b
think words(a%*<|>b%*<|>c,%*<|>)
3
```

# before()
<!-- since: 0.9.0 -->
`before(<string1>[, <string2>])`

  Returns the portion of `<string1>` that occurs before `<string2>`. If `<string2>` isn't in `<string1>`, `<string1>` is returned. This is case-sensitive. An empty `<string2>` is a space. Without `<string2>`, as TinyMUX takes it, the spaces at both ends of `<string1>` are trimmed first.

```sharp
think before(%b%babc def)
abc
```

  Examples:
```sharp
say before(foo bar baz,bar)
You say, "foo"
say before(foo bar baz,r)
You say, "foo ba"
say before(foo bar baz,a)
You say, "foo b"
```


::: seealso
- [AFTER()]
- [FIRST()]
- [LAST()]
- [STR()]
:::
# benchmark()
<!-- since: 0.9.0 -->
`benchmark(<expression>, <number>[, <sendto>])`

  Evaluates `<expression>` `<number>` times, and returns the average, minimum, and maximum time one evaluation took, in microseconds. `<number>` must be at least 1.

  If a `<sendto>` object is given, benchmark() instead sends the times to `<sendto>`, and returns the result of the last evaluation of `<expression>`. You must be able to @pemit `<sendto>`; if you can't, benchmark() returns #-1 without evaluating anything.

  Examples:
```sharp
think benchmark(iter(lnum(1,100), %i0), 200)
think benchmark(add(1,2), 10, me)
```
  Output: the first prints the timings, such as "Average: 110.27   Min: 106   Max: 281". The second prints 3, and you are sent a line of timings in the same form.
# between()
<!-- since: 0.9.0 -->
`between(<low>, <high>, <value>[, <inclusive>])`

  Returns 1 if `<value>` lies between `<low>` and `<high>`, and 0 if it does not. The numbers may have decimals. Both ends are left out of the range unless `<inclusive>` is true.

  Examples:
```sharp
think between(1, 10, 5)
1
think between(1, 10, 10)
0
think between(1, 10, 10, 1)
1
```

::: seealso
- [BOUND()]
- [GT()]
- [LT()]
:::
# bittype()
<!-- since: 0.9.0 -->
`bittype([<object>])`

  Returns how high the roles of `<object>`'s owner rank, as a step on the 0 to 7 scale RhostMUSH and TinyMUX code compares. With no argument, `<object>` is you. Each step is a role, and the owner reaches it by holding a role whose priority is at least that role's:

- 7: God
- 6: `immortal`
- 5: `wizard`
- 4: `royalty`, or `councilor` if lower
- 3: `builder`, or `architect` if lower
- 2: `helper` or `guildmaster`, whichever the game has
- 1: anyone else
- 0: a guest

  A game's own roles fall in by their priority: a `moderator` above royalty is 4. New code asks for a role by name instead: `hasrole(<object>, wizard, 1)` is bittype() at least 5. A RhostMUSH import writes gt(), gte(), lt() and lte() comparing bittype() with a number that way.

  Example:
```sharp
think bittype(#1)
7
```

::: seealso
- [HASROLE()]
- [ROLES()]
:::
# brackets()
<!-- since: 0.9.0 -->
`brackets(<string>)`

  Returns a count of the number of left and right square brackets, parentheses, and curly braces in the string, in that order, as a space-separated list of numbers. This is useful for finding missing or extra brackets in MUSH code. `<string>` is evaluated.

  Example:
```sharp
@desc me=This is [ansi(h,a test)] of the { brackets() function.
think brackets(v(desc))
1 1 2 2 1 0
```
# bnand()
<!-- since: 0.9.0 -->
`bnand(<integer1>, <integer2>)`

  Returns `<integer1>` with every bit that was set in `<integer2>` cleared.


::: seealso
- [Bitwise functions]
:::
# bnot()
<!-- since: 0.9.0 -->
`bnot(<integer>)`

  Returns the bitwise complement of `<integer>`. Every bit set in it is cleared, and every clear bit is set.


::: seealso
- [Bitwise functions]
:::
# bor()
<!-- since: 0.9.0 -->
`bor(<integer>[, ... , <integerN>])`

  Does a bitwise OR of all its arguments, returning the result. (A number with a bit set if that bit appears in any of its arguments).


::: seealso
- [Bitwise functions]
- [LMATH()]
- [LBAND()]
- [mask()]
:::
# bound()
<!-- since: 0.9.0 -->
`bound(<number>, <lower bound>[, <higher bound>])`

  bound() returns `<number>` if it is between `<lower bound>` and `<higher bound>`. If it's lower than `<lower bound>`, `<lower bound>` is returned. If it's higher than `<higher bound>`, `<higher bound>` is returned.

  If you just want to know whether `<number>` is within the range of `<lower>` to `<higher>`, consider using lte(`<lower>`, `<number>`, `<higher>`) instead to get a boolean result.


::: seealso
- [ROUND()]
- [TRUNC()]
:::
# bxor()
<!-- since: 0.9.0 -->
`bxor(<integer>[, ... , <integerN>])`

  Does a bitwise XOR of all its arguments, returning the result. (A number with a bit set if it's set in only one of its arguments).


::: seealso
- [Bitwise functions]
- [LMATH()]
- [LBAND()]
- [mask()]
:::
# capstr()
<!-- since: 0.9.0 -->
`capstr(<string>)`

  Returns `<string>` with the first character capitalized.

  Example:
```sharp
think capstr(foo bar baz)
Foo bar baz
```


::: seealso
- [LCSTR()]
- [UCSTR()]
- [CAPLIST()]
- [LCSTR2()]
- [UCSTR2()]
:::
# cat()
# strcat()
<!-- since: 0.9.0 -->
`cat(<string>[, ... , <stringN>])`<br>
`strcat(<string1>[, ... , <stringN>])`

  These functions concatenate multiple strings together. cat() adds a space between each string; strcat() does not.

  Example:
```sharp
say cat(foo bar, baz blech)
You say, "foo bar baz blech"
say strcat(foo bar, baz blech)
You say, "foo barbaz blech"
```
# checkpass()
<!-- since: 0.9.0 -->
`checkpass(<player>, <string>)`

  Returns 1 if `<string>` matches `<player>`'s password, and 0 otherwise. If `<player>` has no password, this function always returns 0.

  This function needs the `players.moderate` permission (see [roles]).


::: seealso
- [@password]
- [@newpassword]
:::
# choose()
<!-- since: 0.9.0 -->
`choose(<items>, <weights>[, <delimiter>])`

  Picks one element of `<items>` at random. Each element's chance is its weight over the total of all weights. `<weights>` is a space-separated list of whole numbers, one for each element; a negative weight counts as 0. `<delimiter>` separates `<items>` and defaults to a space.

  If every weight is 0 the result is empty. If the two lists have different lengths the result is `#-1 LISTS MUST BE OF EQUAL SIZE`.

  Examples:
```sharp
think choose(red blue green, 0 1 0)
blue
think choose(red|blue|green, 5 1 0, |)
red
```

::: seealso
- [PICKRAND()]
- [RAND()]
- [DISTRIBUTE()]
:::
# chr()
# ord()
<!-- since: 0.9.0 -->
`chr(<number>)`<br>
`ord(<character>)`

  ord() returns the numerical value of the given character. chr() returns the character with the given numerical value.

  chr() refuses control characters (0-31 and 127-159) with #-1 UNPRINTABLE CHARACTER. Unlike PennMUSH, it accepts any Unicode code point, not just 0-255.

  Examples:
```sharp
say ord(A)
You say, "65"
say chr(65)
You say, "A"
```
# clientzone()
<!-- since: 0.9.0 -->
`clientzone(<player|descriptor>)`

  Returns the time zone the player's client reported for its connection, such as Europe/Paris, or nothing when it reported none. The web portal reports the browser's zone. A telnet client reports one when it sends TZ through NEW-ENVIRON, which BSD telnet does after `environ export TZ` and PuTTY does when TZ is set under Connection, Data, Environment variables. Most MUD clients send none.

  The zone is only what the client said. It never changes the player's TZ attribute; softcode decides what to do with it, and the socket\`timezone event says when a client reports one. A player who is not connected gives #-1 NOT CONNECTED. You must be See_All to use this function on another player or a descriptor that is not yours.

  Example, in the web portal:
```sharp
think clientzone(me)
Europe/Paris
```

::: seealso
- [SSL()]
- [TERMINFO()]
- [TIME()]
- [EVENTS]
:::
# clone()
<!-- since: 0.9.0 -->
`clone(<object>[, <new name>[, <dbref>[, preserve]]])`

  This function clones `<object>`, as per @clone, and returns the dbref number of the clone, or #-1 if the object could not be cloned.

  The clone will have the same name as the original object unless you give a `<new name>` for it. Normally, the clone will be created with the first available dbref, but wizards and objects with the PICK_DBREFS power may give an unused `<dbref>` to use instead.

  If the optional fourth argument is the string preserve, acts as @clone/preserve.<br>
  Note: If @create or @clone is restricted or disabled, clone() will also be restricted/disabled.


::: seealso
- [@clone]
- [CREATE()]
- [DIG()]
- [OPEN()]
:::
# cmds()
<!-- since: 0.9.0 -->
`cmds(<player|descriptor>)`

  Returns the number of commands issued by a player during this connection as indicated by WHO.

  You must be a Wizard, Royalty or See_All to use this function on anyone but yourself.


::: seealso
- [Connection functions]
- [@adisconnect]
- [TOTCMDS()]
:::
# sent()
<!-- since: 0.9.0 -->
`sent(<player|descriptor>)`

  Returns the number of characters sent by a player during this connection as indicated by SESSION.

  You must be a Wizard, Royalty or See_All to use this function on anyone but yourself.


::: seealso
- [Connection functions]
- [@adisconnect]
:::
# recv()
<!-- since: 0.9.0 -->
`recv(<player|descriptor>)`

  Returns the number of characters received by a player during this connection as indicated by SESSION.

  You must be a Wizard, Royalty or See_All to use this function on anyone but yourself.


::: seealso
- [Connection functions]
- [@adisconnect]
:::
# comp()
<!-- since: 0.9.0 -->
`comp(<value1>, <value2>[, <type>])`

  comp() compares two values. It returns 0 if they are the same, -1 if `<value1>` is less than/precedes alphabetically `<value2>`, and 1 otherwise.

  By default the comparison is a case-sensitive lexicographic (string) comparison. By giving the optional `<type>`, the comparison can be specified:

      `<type>`            Comparison<br>
        A               Maybe case-sensitive lexicographic (default)<br>
        I               Always case-insensitive lexicographic<br>
        D               Dbrefs of valid objects<br>
        N               Integers<br>
        F               Floating point numbers

  Whether or not the a sort type is case-sensitive or not depends on the particular MUSH and its environment.

  With the `mux_collation` @config option on, a comparison with no `<type>` orders text as TinyMUX does, by letter first and lower case before upper case: `comp(a,B)` is -1, where it is otherwise 1. See [compatibility config].

::: seealso
- [STRMATCH()]
- [EQ()]
- [MEMBER()]
:::
# con()
<!-- since: 0.9.0 -->
`con(<object>)`

  Returns the dbref of the first object in the `<object>`'s inventory.

  You can get the complete contents of any container you may examine, regardless of whether or not objects are dark. You can get the partial contents (obeying DARK/LIGHT/etc.) of your current location or the enactor (%#). You CANNOT get the contents of anything else, regardless of whether or not you have objects in it.


::: seealso
- [LCON()]
- [NEXT()]
:::
# cond()
# condall()
# ncond()
# ncondall()
<!-- since: 0.9.0 -->
`cond(<cond>, <expr>[, ... , <condN>, <exprN>][, <default>])`<br>
`condall(<cond>, <expr>[, ... , <condN>, <exprN>][, <default>])`<br>
`ncond(<cond>, <expr>[, ... , <condN>, <exprN>][, <default>])`<br>
`ncondall(<cond>, <expr>[, ... , <condN>, <exprN>][, <default>])`

  cond() evaluates `<cond>`s until one returns a true value. Should none return true, `<default>` is returned.

  condall() returns all `<expr>`s for those `<cond>`s that evaluate to true, or `<default>` if none are true.

  ncond() and ncondall() are identical to cond(), except it returns `<expr>`s for which `<cond>`s evaluate to false.

  Examples:
```sharp
say cond(0,This is false,#-1,This is also false,#123,This is true)
You say, "This is true"
```

    > say ncond(0,This is false,#-1,This is also false,#123,This is true)<br>
    You say, "This is false"

    > say ncondall(0,This is false,#-1,This is also false,#123,This is true)<br>
    You say, "This is falseThis is also false"


::: seealso
- [FIRSTOF()]
- [ALLOF()]
:::
# config()
<!-- since: 0.9.0 -->
`config([<option>])`

  With no arguments, config() returns a list of config option names. If `<option>` is given, config() returns the value of the given option Boolean configuration options will return values of "Yes" or "No". An option that maps names to lists of words, such as `command_aliases`, returns each entry as `<name>=<words>`, the entries separated by `|`.

  Example:
```sharp
think config(money_singular)
Penny
think config(command_aliases)
@ATRCHOWN=@attrchown|@ATRLOCK=@attrlock|@EDIT=@gedit|...
```

# conn()
<!-- since: 0.9.0 -->
`conn(<player|descriptor>)`

  This function returns the number of seconds a player has been connected. `<player>` should be the full name of a player or a dbref. You can also use a `<descriptor>` to get connection information for a specific connection when a player is connected more than once. Wizards can also specify the descriptor of a connection which is still at the login screen.

  This function returns -1 for invalid `<player|descriptor>`s, offline players and players who are dark, if the caller is not able to see them.


::: seealso
- [Connection functions]
- [CONNECTED]
- [CONNTOTAL()]
- [IDLESECS()]
:::
# controls()
<!-- since: 0.9.0 -->
`controls(<object>, <victim>[/<attribute>])`

  With no `<attribute>`, this function returns 1 if `<object>` controls `<victim>`, or 0, if it does not. With an `<attribute>`, it will return 1 if `<object>` could successfully set `<attribute>` on `<victim>` (or alter `<attribute>`, if it already exists). If `<object>` or `<victim>` cannot be matched, it returns #-1 ARG1 NOT FOUND or #-1 ARG2 NOT FOUND, and an `<attribute>` that is not a valid name returns #-1 BAD ATTR NAME. You must control `<object>` or `<victim>`, or be See_All; otherwise it returns #-1 PERMISSION DENIED.


::: seealso
- [VISIBLE()]
- [CONTROL]
:::
# convsecs()
# convutcsecs()
<!-- since: 0.9.0 -->
`convsecs(<seconds>[, <timezone>[, <places>]])`<br>
`convutcsecs(<seconds>)`

  This function converts `<seconds>` (the number of seconds which have elapsed since midnight on January 1, 1970 UTC) to a time string. Because it's based on UTC, but returns local time, convsecs(0) is not going to be "Thu Jan 1 00:00:00 1970" unless you're in the UTC (GMT) timezone.

  If a `<timezone>` argument is given, the return value is based on that timezone instead of the MUSH server's local time. See [timezones] for more information on valid timezones.

  A third argument, as TinyMUX takes it, gives the seconds up to `<places>` decimal places, at most 7; trailing zeros are dropped, and an empty or `local` timezone is the server's. `think convsecs(1000000000.5,utc,3)` gives `Sun Sep 09 01:46:40.5 2001`.

  Negative values for `<seconds>`, representing dates prior to 1970, are allowed.

  convutcsecs(`<seconds>`) is an alias for convsecs(`<seconds>`, utc).

  Examples:
```sharp
say secs()
You say, "709395750"
```
```sharp
    > say convsecs(709395750)
    You say, "Wed Jun 24 10:22:54 1992"
```
```sharp
    > say convutcsecs(709395750)
    You say, "Wed Jun 24 14:22:30 1992"
```

::: seealso
- [CONVTIME()]
- [time()]
- [timefmt()]
:::
# cos()
<!-- since: 0.9.0 -->
`cos(<angle>[, <angle type>])`

  Returns the cosine of `<angle>`. Angle must be in the given angle type, or radians by default.

  Examples:
```sharp
say cos(90, d)
You say, "0"
```
```sharp
    > say cos(1.570796)
    You say, "0"
```

  See [angles] for more on the angle type.

::: seealso
- [ACOS()]
- [ASIN()]
- [ATAN()]
- [CTU()]
- [SIN()]
- [TAN()]
- [Angles]
- [ATAN2()]
- [COSH()]
:::
# cpad()
<!-- since: 0.9.0 -->
`cpad(<string>, <width>[, <fill>])`

  Centers `<string>` in a field `<width>` characters wide, as TinyMUX's cpad() does. The `<fill>` pattern, a space by default, repeats across the whole field from its first character, and `<string>` is laid over the middle, so the right side carries on the pattern rather than starting it again as center() does. A `<string>` wider than the field is returned whole, whatever `mux_justify` says.

  Examples:
```sharp
think cpad(a,5,-)
--a--
think cpad(foo,12,=+)
=+=+foo+=+=+
```

::: seealso
- [CENTER()]
- [LPAD()]
- [RPAD()]
:::
# crc32()
<!-- since: 0.9.0 -->
`crc32([<string1>[, ... <stringN>]])`

  Returns the CRC-32 checksum of the strings as one unsigned number. The strings are checked one after another, so crc32(ab, c) is the same as crc32(abc). Markup is left out, and the text is read as UTF-8.

  Examples:
```sharp
think crc32(MUX)
629126998
think crc32(M, UX)
629126998
```

::: seealso
- [DIGEST()]
- [SHA1()]
:::
# pcreate()
<!-- since: 0.9.0 -->
`pcreate(<name>, <password>[, <dbref>])`

  Creates a player with a given `<name>` and `<password>`, and returns its dbref. Only wizards and holders of the Player_Create power may use it, as with [@pcreate].

  The optional third argument can be used to specify an unused dbref for the new player.


::: seealso
- [@pcreate]
- [CREATE()]
- [DIG()]
- [OPEN()]
:::
# create()
<!-- since: 0.9.0 -->
`create(<object>[, <cost>[, <dbref>]])`

   This function creates an object with name `<object>`, and returns the dbref number of the created object. It returns #-1 on error. The `<cost>` argument is accepted but ignored.

   Wizards and objects with the PICK_DBREFS power may also specify an unused `<dbref>` for the new object.


::: seealso
- [@create]
- [PCREATE()]
- [DIG()]
- [OPEN()]
- [LASTCREATE()]
:::
# ctime()
# csecs()
<!-- since: 0.9.0 -->
`ctime(<object>[, <utc>])`<br>
`csecs(<object>[, <precision>])`

  ctime() returns the date and time that `<object>` was created. The time returned is in the server's local timezone, unless `<utc>` is true, in which case the time is in the UTC timezone.

  csecs() returns the time as the number of seconds since the epoch. Anyone can get the creation time of any object in the game.


::: seealso
- [MTIME()]
- [time()]
- [SECS()]
- [OBJID()]
:::
# Angles

  In any function which accepts an angle type, the argument can be one of 'd' for degrees, 'r' for radians, or 'g' for gradians. Gradians are not used often, but it's included for completeness.

  As a refresher, there are 180 degrees in pi radians in 200 gradians.


::: seealso
- [ACOS()]
- [ASIN()]
- [ATAN()]
- [COS()]
- [CTU()]
- [SIN()]
- [TAN()]
:::
# ctu()
<!-- since: 0.9.0 -->
`ctu(<angle>, <from>, <to>)`

  Converts between the different ways to measure angles. `<from>` controls what the angle is treated as, and `<to>` what form it is turned into. See HELP ANGLES for more information.

  Example:
```sharp
say 90 degrees is [ctu(90, d, r)] radians
You say, "90 degrees is 1.570796 radians"
```


::: seealso
- [ACOS()]
- [ASIN()]
- [ATAN()]
- [COS()]
- [SIN()]
- [TAN()]
- [Angles]
- [ATAN2()]
:::
# dec()
<!-- since: 0.9.0 -->
`dec(<integer>)`<br>
`dec(<string-ending-in-integer>)`

  dec() returns the given `<integer>` minus 1. If given a string that ends in an integer, it decrements only the final integer portion. That is:

```sharp
    > think dec(3)
    2
```
```sharp
    > think dec(hi3)
    hi2
```
```sharp
    > think dec(1.3.3)
    1.3.2
```
```sharp
    > think dec(1.3)
    1.2
```

  Note especially the last example, which will trip you up if you use floating point numbers with dec() and expect it to work like sub().

  If the null_eq_zero @config option is on, using dec() on a string which does not end in an integer will return `<string>`-1. When null_eq_zero is turned off, it will return an error.


::: seealso
- [INC()]
- [SUB()]
:::
# decomposeweb()
<!-- since: 0.9.0 -->
`decomposeweb(<string>)`

  Returns `<string>` as HTML, ready to place in a web page. Characters such as `<` and `&` in the text are encoded, and colour, links, tags and other markup are written as the HTML the web portal uses for them.

  Example:
```sharp
think decomposeweb(a<b> [ansi(hr,red)])
a&lt;b&gt; <span style="color: var(--ms-ansi-9, #ff5555)">red</span>
```

  This is a SharpMUSH function; PennMUSH has no decomposeweb().


::: seealso
- [DECOMPOSE()]
- [ansi()]
- [RENDER()]
:::
# decompose()
<!-- since: 0.9.0 -->
`decompose(<string>)`

  decompose() works like escape() with the additional caveat that it inserts parse-able characters to recreate `<string>` exactly after one parsing. It takes care of multiple spaces, '%r's, and '%t's.

  Example:
```sharp
think decompose(This is \[a [ansi(y,test)]\][space(3)])
This is \[a%b[ansi(y,test)]\] %b%b
```

  A marked list separator decomposes into the `%*<...>` that makes it: see [list separators].

```sharp
think decompose(a|b%*<|>c)
a|b%*<|>c
```

  A layout (box(), rule(), flex(), item(), figure(), ifpicture(), iflink(), fields(), tree(), node(), gauge(), bullets(), grid(), datatable(), datacolumns() and gradient()) decomposes into the call that builds it, with only the options that differ from the function's defaults. The game's layout_border and layout_theme are left out, so the call takes whatever the game has when it runs. A datacolumns() comes back as the datatable() it draws, and a badge() as its ansi().

```sharp
think decompose(box(Hello,Greeting,30,{{"border":"ascii"}}))
[box(Hello,Greeting,30,{{"border":"ascii"}})]
```


::: seealso
- [@decompile output switches]
- [ESCAPE()]
- [SECURE()]
- [DECOMPOSEWEB()]
:::
# default()
<!-- since: 0.9.0 -->
`default([<obj>/]<attr>[, ... ,[<objN>]/<attrN>], <default>)`

  This function returns the value of the first `<obj>`/`<attr>` that exists, as if retrieved via the get() function. If none of them exists, it evaluates `<default>` and returns that; `<default>` is only evaluated then. An attribute you may not read is refused with `#-1 NO PERMISSION TO GET ATTRIBUTE`, not answered with `<default>`. Note further than an empty attribute counts as an existing attribute.

  This is useful for code that needs to return the value of an attribute, or an error message or default case, if that attribute does not exist.

  `<obj>` can be an account's `#acct:<key>`, which [account()] returns, as for [get()].

  Examples:
```sharp
&TEST me=apple orange banana
say default(me/Test, No fruits!)
You say, "apple orange banana"
```
```sharp
    > &TEST ME
    > say default(me/Test, No fruits!)
    You say, "No fruits!"
```

::: seealso
- [GET()]
- [HASATTR()]
- [u()]
- [EDEFAULT()]
- [UDEFAULT()]
- [STRFIRSTOF()]
- [ULDEFAULT()]
:::
# destroy()
<!-- since: 0.9.0 -->
`destroy(<object>)`

  Does what `@destroy <object>` does, and returns nothing. @destroy's messages are sent to you. The function is refused when you may not use @destroy, and when side-effect functions are turned off.

::: seealso
- [@destroy]
- [CREATE()]
:::
# strdelete()
# delete()
<!-- since: 0.9.0 -->
`strdelete(<string>, <first>, <len>)`

  Return a modified `<string>`, with `<len>` characters starting after the character at position `<first>` deleted. In other words, it copies `<first>` characters, skips `<len>` characters, and then copies the remainder of the string. If `<len>` is negative, deletes characters leftwards from `<first>`. Characters are numbered starting at 0.

  Examples:
```sharp
say strdelete(abcdefgh, 3, 2)
You say, "abcfgh"
```
```sharp
    > say strdelete(abcdefgh, 3, -2)
    You say, "abcdefgh"
```
  A negative `<len>` deletes nothing. PennMUSH's own help claims it deletes backwards from
  `<first>`, but fun_delete leaves the count negative and ansi_string_delete returns early on it,
  so 1.8.8 answers the string untouched; SharpMUSH follows the code.

  A `<first>` past the end of the string, and a `<len>` of zero, likewise answer the string
  untouched. A negative `<first>` is `#-1 OUT OF RANGE`.

  delete() is an alias for strdelete(), for backwards compatability.


::: seealso
- [STRREPLACE()]
- [STRINSERT()]
- [MID()]
- [LDELETE()]
:::
# die()
<!-- since: 0.9.0 -->
`die(<number of times to roll die>, <number of sides on die>[, <show>])`

  This function simulates rolling dice. It "rolls" a die with a given number of sides, a certain number of times, and adds the results. For example, DIE(2, 6) would roll "2d6" - two six-sided dice, generating a result in the range 2-12. The maximum number of dice this function will roll in a single call is 700. If `<show>` is true, the result will be a space-seperated list of the individual rolls rather than their sum.

  Examples:
```sharp
think die(3, 6)
6
think die(3, 6, 1)
5 2 1
```

::: seealso
- [RAND()]
- [ROLL()]
- [DISTRIBUTE()]
- [LRAND()]
- [SUCCESSES()]
:::
# dig()
<!-- since: 0.9.0 -->
`dig(<name>[, <exit to>[, <exit from>[, <room dbref>, <to dbref>, <from dbref>]]])`

  This function digs a room called `<name>`, and optionally opens and links `<exit to>` and `<exit from>`, like the normal @dig command. It returns the dbref number of the new room.

  Wizards and objects with the PICK_DBREFS power can supply optional fourth through sixth arguments to specify unused dbrefs for the new room and exits.


::: seealso
- [@dig]
- [OPEN()]
- [@open]
- [CREATE()]
- [PCREATE()]
- [CLONE()]
- [LASTCREATE()]
:::
# digest()
# MD5
# SHA1
# Checksum
# Hash
<!-- since: 0.9.0 -->
`digest(list)`<br>
`digest(<algorithm>, <string>)`

  Returns a checksum (hash, digest, etc.) of `<string>` using the given `<algorithm>`. The result is a unique large number represented in base 16.

  The supported algorithms are:

  md5 sha1 sha256 sha384 sha512

  digest(list) returns that list. An unknown algorithm gives #-1 ARGUMENT OUT OF RANGE.

  Example:
```sharp
think iter(digest(list), %i0(foo) => [digest(%i0, foo)], %b, %r)
MD5(foo) => acbd18db4cc2f85cedef654fccc4a4d8
SHA1(foo) => 0beec7b5ea3f0fdbc95d0dd47f3c5bc275da8a33
SHA256(foo) => 2c26b46b68ffc68ff99b453c1d30413413422d706483bfa0f98a5e886266e7ae
...
```


::: seealso
- [ENCODE64()]
- [ENCRYPT()]
- [HMAC()]
:::
# dist2d()
<!-- since: 0.9.0 -->
`dist2d(<x1>, <y1>, <x2>, <y2>)`

  Returns the distance between two points in the Cartesian plane that have coordinates (`<x1>`, `<y1>`) and (`<x2>`, `<y2>`).


::: seealso
- [DIST3D()]
- [LMATH()]
:::
# dist3d()
<!-- since: 0.9.0 -->
`dist3d(<x1>, <y1>, <z1>, <x2>, <y2>, <z2>)`

  Returns the distance between two points in space, with coordinates (`<x1>`, `<y1>`, `<z1>`) and (`<x2>`, `<y2>`, `<z2>`).


::: seealso
- [DIST2D()]
- [LMATH()]
:::
# distribute()
<!-- since: 0.9.0 -->
`distribute(<points>, <bins>[, <osep>])`

  Shares `<points>` out at random among `<bins>` bins, each point going to any bin with the same chance, and returns how many points each bin got. `<points>` may be 0 to 1,000,000 and `<bins>` 1 to 2,000. `<osep>` separates the counts and defaults to a space.

  Examples:
```sharp
think distribute(10, 1)
10
think distribute(0, 3, |)
0|0|0
think distribute(100, 4)
27 22 26 25
```

::: seealso
- [CHOOSE()]
- [DIE()]
- [LRAND()]
:::
# div()
# floordiv()
# fdiv()
<!-- since: 0.9.0 -->
`div(<number1>, <number2>[, ... , <numberN>])`<br>
`fdiv(<number1>, <number2>[, ... , <numberN>])`<br>
`floordiv(<number1>, <number2>[, ... , <numberN>])`

  These functions divide `<number1>` by `<number2>` (and, for each subsequent argument, divide the previous result by `<numberN>`) and return the final result.

  div() returns the integer part of the quotient. floordiv() returns the largest integer less than or equal to the quotient; for positive numbers, they are identical, but for negative numbers they may differ. fdiv() returns the floating-point quotient.

  Examples:
```sharp
   div(13,4)          ==>   3      and     floordiv(13,4)     ==>   3
   div(-13,4)         ==>  -3      but     floordiv(-13,4)    ==>  -4
   div(13,-4)         ==>  -3      but     floordiv(13,-4)    ==>  -4
   div(-13,-4)        ==>   3      and     floordiv(-13,-4)   ==>   3

   fdiv(13,4)         ==>  3.25            fdiv(-13,4)        ==> -3.25
   fdiv(13,-4)        ==>  -3.25           fdiv(-13,-4)       ==>  3.25
```

  Note that add(mul(div(%0,%1),%1),remainder(%0,%1)) always yields %0, and add(mul(floordiv(%0,%1),%1),modulo(%0,%1)) also always yields %0.


::: seealso
- [MOD()]
- [LMATH()]
- [ladd()]
:::
# doing()
<!-- since: 0.9.0 -->
`doing(<player|descriptor>)`

  When given the name of a player or descriptor, doing() returns the player's @doing. If no matching player or descriptor is found, or the descriptor is not yet connected to a player, an empty string is returned.


::: seealso
- [@poll]
- [@doing]
- [POLL()]
:::
# e()
# every()
# some()
<!-- since: 0.9.0 -->
`every([<object>/]<attribute>, <list>[, <delimiter>[, <register>]])`<br>
`some([<object>/]<attribute>, <list>[, <delimiter>[, <register>]])`

  These functions evaluate `<attribute>` as a boolean predicate against each element of `<list>` (the element is passed as %0), and return 1 or 0. An element passes when the result is boolean-true, by the same rule as filterbool().

  every() returns 1 if EVERY element passes, and 0 otherwise. An empty list is vacuously true: every() returns 1.

  some() returns 1 if ANY element passes, and 0 otherwise. An empty list returns 0.

  If `<register>` is given, the q-register of that name is set to the delimiter-joined list of the elements that did NOT pass the predicate (an empty string when none failed), the same reject-capture convention as filterq(). Without a register, evaluation short-circuits (every() stops at the first failure, some() at the first success); requesting a register evaluates the whole list so every failure is collected.

  Example: validate input and name the offenders:
```sharp
> &ISNUM me=isnum(%0)
> think [every(ISNUM, 12 apples 7 pears, , bad)]: %q<bad>
0: apples pears
```

  The same shape works as a command guard: `@assert every(ISNUM, %0, , bad)=@pemit %#=Not numbers: %q<bad>`


::: seealso
- [FILTER()]
- [FILTERQ()]
- [setq()]
- [CHAIN()]
:::
# exp()
`e([<number>])`

  With no argument, returns the value of "e" (2.71828182845904523536, rounded to the game's float_precision setting).

  If a `<number>` is given, it returns e to the power of `<number>`.

  exp() is an alias for e().

::: seealso
- [POWER()]
- [LOG()]
:::
# edefault()
<!-- since: 0.9.0 -->
`edefault([<obj>/]<attr>, <default case>)`

  This function returns the evaluated value of `<obj>`/`<attr>`, as if retrieved via the get_eval() function, if the attribute exists. Otherwise, it evaluates `<default case>`, and returns that; `<default case>` is only evaluated then. An attribute you may not read is refused with `#-1 NO PERMISSION TO GET ATTRIBUTE`, not answered with `<default case>`.

  Example:
```sharp
&TEST me=You have lost [rand(10)] marbles.
say edefault(me/Test,You have no marbles.)
You say, "You have lost 6 marbles."
```

    > &TEST me<br>
    > say edefault(me/Test,You have no marbles.)<br>
    You say, "You have no marbles."


::: seealso
- [GET()]
- [EVAL()]
- [u()]
- [DEFAULT()]
- [UDEFAULT()]
- [HASATTR()]
- [GET_EVAL()]
- [ULDEFAULT()]
:::
# edit()
<!-- since: 0.9.0 -->
`edit(<string>, <search>, <replace>[, ... , <searchN>, <replaceN>])`

  For each given `<search>` and `<replace>` pair, edit() replaces all occurrences of `<search>` in `<string>` with the corresponding `<replace>`.

  If `<search>` is a caret (^), `<replace>` is prepended.<br>
  If `<search>` is a dollar sign ($), `<replace>` is appended.<br>
  If `<search>` is an empty string, `<replace>` is inserted between every character, and before the first and after the last.<br>
  If `<replace>` is an empty string, `<search>` is deleted from the string.

  Example:
```sharp
say edit(this is a test,^,I think%b,$,.,a test,an exam)
You say, "I think this is an exam."
```

  edit() can not replace a literal single ^ or $. Use regedit() for that.

  With the `rhost_edit` option on, edit() takes RhostMUSH's form, `edit(<string>, <search>, <replace>[, <first only>[, <ansi mode>]])`: a fourth argument starting with a nonzero number replaces only the first match, and the fifth is accepted and ignored. This form comes from RhostMUSH; see [compatibility config].


::: seealso
- [@edit]
- [REGEDIT()]
- [LEDIT()]
- [REGEDITALLI()]
:::
# elements()
<!-- since: 0.9.0 -->
`elements(<list of words>, <list of numbers>[, <delim>[, <osep>]])`

  This function returns the words in `<list of words>` that are in the positions specified by `<list of numbers>`. The `<list of words>` are assumed to be space-separated, unless a `<delim>` is given. If `<osep>` is given, the matching words are separated by `<osep>`, otherwise by `<delim>`.

  If any of the `<list of numbers>` is negative, it counts backwards from the end of the list of words, with -1 being the last word, -2 the word before last, and so on.

  Examples:
```sharp
say elements(Foo Ack Beep Moo Zot,2 4)
You say, "Ack Moo"
```

    > say elements(Foof|Ack|Beep|Moo,3 1,|)<br>
    You say, "Beep|Foof"

    > say elements(The last word is foo, -1)<br>
    You say, "foo"


::: seealso
- [EXTRACT()]
- [INDEX()]
- [GRAB()]
- [ELEMENTPOS()]
- [REGRABI()]
:::
# elock()
<!-- since: 0.9.0 -->
`elock(<object>[/<locktype>], <victim>)`

  elock() returns 1 if the `<victim>` would pass the @lock/`<locktype>` on `<object>`, and 0 if it would fail. Any locktype can be given, including user-defined "user:" @locks. If no `<locktype>` is given, it defaults to the Basic lock.

  You must be able to examine the lock, which means either that you must control `<object>`, it must be @set VISUAL, or the `<locktype>` lock must be @lset VISUAL.

  If the lock has a `role^` or `perm^` key, you must also be allowed to see the roles of `<victim>` (see [roles seeing]). If you may not, elock() returns `#-1 PERMISSION DENIED`.

  Examples:
```sharp
@lock/drop Dancing Slippers=#0
think elock(Dancing Slippers/drop, Princess)
0
```

    > @lock/user:test map==*Fred|=*George<br>
    > think elock(map/test,*Snape)<br>
    0


::: seealso
- [LOCKING]
- [locktypes]
- [TESTLOCK()]
- [LOCKFILTER()]
- [@lset]
- [@lock/user:<name>]
- [LOCK()]
:::
# emit()
# nsemit()
<!-- since: 0.9.0 -->
`emit(<message>)`<br>
`nsemit(<message>)`

  Sends a message to the room, as per @emit.

  nsemit() works like @nsemit.


::: seealso
- [PEMIT()]
- [REMIT()]
- [NSLEMIT()]
- [OEMIT()]
- [ZEMIT()]
:::
# encode64()
# decode64()
# Base64
<!-- since: 0.9.0 -->
`encode64(<string>)`<br>
`decode64(<string>)`

  encode64() returns `<string>` encoded using base-64 format.

  decode64() converts a base-64 encoded `<string>` back to its original form.


::: seealso
- [ENCRYPT()]
- [DIGEST()]
:::
# encrypt()
# decrypt()
<!-- since: 0.9.0 -->
`encrypt(<string>, <password>[, <encode>])`<br>
`decrypt(<string>, <password>[, <encoded>])`

  encrypt() returns an encrypted string produced by a simple password-based encrypted algorithm. Good passwords are long passwords. This is not high-security encryption.

  If the optional `<encode>` argument is true, the resulting string is further encoded in base-64 so that it only contains alphanumeric characters.

  decrypt() decrypts a string encrypted with encrypt(). The `<encoded>` argument indicates that the encrypted string was base-64 encoded.


::: seealso
- [ENCODE64()]
- [DIGEST()]
:::
# entrances()
<!-- since: 0.9.0 -->
`entrances([<object>[, <type>[, <begin>[, <end>]]]])`

  With no arguments, the entrances() function returns a list of all exits, things, players, and rooms linked to your location, like @entrances. You can specify an object other than your current location with `<object>`. You can limit the type of objects found by specifying one or more of the following for `<type>`:<br>
        a        all (default)<br>
        e        exits<br>
        t        things<br>
        p        players<br>
        r        rooms

  You can also limit the range of the dbrefs searched by giving `<begin>` and `<end>`. If you control `<object>`, or have the Search or See_All powers, all objects linked to `<object>` are returned. Otherwise, only objects you can examine will be included.


::: seealso
- [lsearch()]
- [@entrances]
:::
# eq()
<!-- since: 0.9.0 -->
`eq(<number1>, <number2>[, ... , <numberN>])`

  Takes two or more `<number>`s, and returns 1 if they are all equal, and 0 otherwise.


::: seealso
- [NEQ()]
- [LMATH()]
- [COMP()]
- [GT()]
- [GTE()]
:::
# error()
<!-- since: 0.9.0 -->
`error([<object>])`

  Returns the message a command that matches nothing gets. RhostMUSH softcode calls it to answer a player who may not use a command as if the command did not exist. `<object>` is accepted and changes nothing.

  Example:
```sharp
say error()
You say, "Huh?  (Type "help" for help.)"
```

::: seealso
- [HUH_COMMAND]
:::
# escape()
<!-- since: 0.9.0 -->
`escape(<string>)`

  The escape() function "escapes out" potentially "dangerous" characters, preventing function evaluation in the next pass of the parser. It returns `<string>` after adding the escape character ('\') at the beginning of the string, and before the following characters:

  %  ;  [  ]  {  }  \ ( ) , ^ $

  This function prevents code injection in strings entered by players. It is only needed when `<string>` will be passed through a command or function which will evaluate it again, which can usually be avoided. Since the function preserves the original string, it is, in most cases, a better choice than secure(), but decompose() is often better still.

  Marked list separators in `<string>` lose their mark, as with unmark(): see [list separators].


::: seealso
- [DECOMPOSE()]
- [SECURE()]
- [UNMARK()]
- []]
- [escapex()]
- [SECUREX()]
:::
# eval()
# get_eval()
<!-- since: 0.9.0 -->
`eval(<object>, <attribute>)`<br>
`eval(<string>)`<br>
`get_eval(<object>/<attribute>)`

  eval() with one argument, as TinyMUX takes it, evaluates `<string>` once more, as s() does: `think eval(lit([add(1,2)]))` gives `3`.

  eval() and get_eval() are similar to ufun(), in that they evaluate the given `<attribute>` on `<object>`. However, they change the enactor (%#) to the object executing the eval (%!). It does not modify the stack (%0-%9), so the attribute being evaled sees the same values for them that the calling code does. Unless you need this behavior, it is better to use u() instead, which hides the caller's stack.

  Example:
```sharp
&TEST Foo=%b%b%b-[name(me)] (%n)
&CMD Foo=$test: @emit ufun(me/test) ; @emit eval(me, test)
test
-Foo (Mike)
-Foo (Foo)
```


::: seealso
- [GET()]
- [u()]
- [EDEFAULT()]
:::
# exit()
<!-- since: 0.9.0 -->
`exit(<object>)`

  Returns the dbref of the first exit in room `<object>`.

  You can get the complete exit list of any room you may examine, regardless of whether or not exits are dark. You can get the partial exit list (obeying DARK/LIGHT/etc.) of your current location or the enactor (%#). You CANNOT get the exit list of anything else, regardless of whether or not you have objects in it.


::: seealso
- [LEXITS()]
- [NEXT()]
:::
# extract()
<!-- since: 0.9.0 -->
`extract(<list>[, <first>[, <length>[, <delimiter>[, <osep>]]]])`

  This function returns `<length>` elements of `<list>`, counting from the `<first>`th element. If `<length>` is not specified, the default is 1, so extract(`<list>`,3) acts like elements(`<list>`,3). If `<first>` is not specified, the default is the 1, so extract(`<list>`) acts like first(`<list>`).

  If `<first>` is negative, extract() will begin counting backwards from the end of `<list>`, so -1 starts at the last element, -2 the element before last, and so on.

  If `<length>` is negative, extract() will return up to and including the `<length>`th element from the right, so -1 will extract up to the last element, -2 up to the element before last, and so on.

  `<osep>`, as in TinyMUX, separates the elements returned; it defaults to `<delimiter>`.

  Examples:
```sharp
think extract(This is a test string,3,2)
a test
think extract(Skip the first and last elements, 2, -2)
the first and last
think extract(Get just the last three elements,-3, 3)
last three elements
think extract(a|b|c|d,2,2,|,-)
b-c
```


::: seealso
- [INDEX()]
- [ELEMENTS()]
- [GRAB()]
- [BUTLAST()]
- [DELEXTRACT()]
- [REGRABI()]
:::
# filter()
# filterbool()
<!-- since: 0.9.0 -->
`filter([<obj>/]<attr>, <list>[, <delimiter>[, <osep>[, ..., <argN>]]])`<br>
`filterbool([<obj>]/<attr>, <list>[, <delimiter>[, <osep>[, ..., <argN>]]])`

  These functions returns the elements of `<list>` for which a user-defined function evaluates to "1" (for filter()), or to a boolean true value (for filterbool()). That function is specified by the first argument (just as with the ufun() function), and the element of the list being tested is passed to that user-defined function as %0. Up to 31 further `<arg>`s can be specified, and will be available in the function as v(1) to v(31).

  `<delimiter>` defaults to a space, and `<osep>` defaults to `<delimiter>`. An empty `<osep>` puts nothing between the elements, unless `<arg>`s follow it, when it is `<delimiter>`, as on RhostMUSH.

  filter(`<obj>`/`<attr>`, `<list>`) is roughly equivalent to squish(iter(`<list>`, switch(ufun(`<obj>`/`<attr>`, %i0),1,%i0,))) though the filter() version is much more efficient.

  Example:
```sharp
&IS_ODD test=mod(%0,2)
say filter(test/is_odd, 1 2 3 4 5 6)
You say, "1 3 5"
```


::: seealso
- [anonymous attributes]
- [FIRSTOF()]
- [ALLOF()]
- [LOCKFILTER()]
- [FILTERQ()]
- [E()]
- [boolean values]
:::
# filterq()
<!-- since: 0.9.0 -->
`filterq(<register>, [<object>/]<attribute>, <list>[, <delimiter>[, <osep>[, <arg1>[, ... , <argN>]]]])`

  filterq() is filter() with reject-capture: it returns the elements of `<list>` for which `<attribute>` evaluates to exactly 1, osep-joined, and ALSO sets the q-register `<register>` to the elements that were filtered OUT (osep-joined; an empty string when nothing was rejected).

  The register is the FIRST argument, following the setq()/setr() convention, because filter()'s positions after `<osep>` already carry extra predicate arguments (available to each evaluation as %1, %2, ...) for PennMUSH compatibility. filterq() keeps those extra arguments, shifted one position to the right.

  Example:
```sharp
> &ISNUM me=isnum(%0)
> think Kept: [filterq(bad, ISNUM, 12 apples 7 pears)] / Dropped: %q<bad>
Kept: 12 7 / Dropped: apples pears
```


::: seealso
- [FILTER()]
- [E()]
- [setq()]
- [FILTERBOOL()]
- [SOME()]
:::
# findable()
<!-- since: 0.9.0 -->
`findable(<object>, <victim>)`

  This function returns 1 if `<object>` can locate `<victim>`, or 0 if it cannot. If `<object>` or `<victim>` cannot be matched, it returns #-1 ARG1 NOT FOUND or #-1 ARG2 NOT FOUND, and an `<attribute>` that is not a valid name returns #-1 BAD ATTR NAME. You must control `<object>` or `<victim>`, or be See_All; otherwise it returns #-1 PERMISSION DENIED.

  The object executing the function needs to be see_all or control either `<object>` or `<victim>`.


::: seealso
- [locate()]
- [LOC()]
- [NEARBY()]
:::
# first()
<!-- since: 0.9.0 -->
`first(<list>[, <delimiter>])`

  Returns the first element of a list.


::: seealso
- [BEFORE()]
- [REST()]
- [LAST()]
- [FIRSTOF()]
- [STRFIRSTOF()]
- [BUTLAST()]
- [STRALLOF()]
:::
# firstof()
<!-- since: 0.9.0 -->
`firstof([<expr>, ... , <exprN>][, <default>])`

  Returns the first evaluated `<expr>` that is true. If no `<expr>` arguments are true, `<default>` is returned.

  The meaning of true or false is dependent on configuration options as explained in the 'BOOLEAN VALUES' help topics.

  This function evaluates arguments one at a time, stopping as soon as one is true.

  Examples:
```sharp
say firstof(0,2)
You say, "2"
```

    > say firstof(10,11,0)<br>
    You say, "10"

    > say firstof(grab(the cat,mommy),grab(in the hat,daddy),#-1 Error)<br>
    You say, "#-1 Error"

    > say firstof(get(%#/royal cheese),#-1 This Has No Meaning,0,)<br>
    You say, ""


::: seealso
- [ALLOF()]
- [boolean values]
- [STRFIRSTOF()]
- [FILTER()]
- [FIRST()]
:::
# flags()
<!-- since: 0.9.0 -->
`flags()`<br>
`flags([<object>[/<attribute>]])`

  With no arguments, flags() returns a string consisting of the flag letters for each flag on the MUSH. Note that some flags have no letter, and mutlple flags may have the same letter (and so will appear multiple times).

  If an `<object>` is given, flags() returns 'P', 'T', 'R' or 'E', depending on whether `<object>` is a player, thing, room, or exit, followed by the flag letter for each flag set on `<object>`.

  With an `<object>`/`<attribute>`, the flag letters for each flag set on the given `<attribute>` are returned.

  Examples:
```sharp
@create Test
@set Test=no_command puppet
think flags(Test)
Tnp
```

    > think flags(me/describe)<br>
    $vp


::: seealso
- [LFLAGS()]
- [LIST()]
- [ANDLFLAGS()]
- [flags]
- [ORLFLAGS()]
:::
# lflags()
<!-- since: 0.9.0 -->
`lflags()`<br>
`lflags(<object>[/<attribute>])`

  With an argument, lflags() returns a space-separated list consisting of the names of all the flags attached to `<object>`, or `<object>`'s `<attribute>`.

  Given no arguments, this function returns a space-separated list of all flag names known to the server, as per @list/flags.

  Examples:
```sharp
@create Test
@set Test=no_command puppet
think flags(Test)
NO_COMMAND PUPPET
```

    > think flags(me/describe)<br>
    NO_COMMAND VISUAL


::: seealso
- [FLAGS()]
- [LIST()]
- [ANDLFLAGS()]
- [ORLFLAGS()]
:::
# flip()
# reverse()
<!-- since: 0.9.0 -->
`flip(<string>)`

  flip() reverses a string. reverse() is an alias for flip().

  Example:
```sharp
say flip(foo bar baz)
You say, "zab rab oof"
```


::: seealso
- [REVWORDS()]
:::
# fmod()
<!-- since: 0.9.0 -->
`fmod(<number>, <divisor>)`

  Similar to remainder() but may take floating point arguments. The return value is `<number>` - n * `<divisor>`, where n is the quotient of `<number>` / `<divisor>`, rounded towards zero. The result has the same sign as `<number>` and a magnitude less than the magnitude of `<divisor>`.

  Example:
```sharp
think fmod(6.1,2.5)
1.1
```

::: seealso
- [DIV()]
- [MOD()]
- [LMATH()]
:::
# followers()
<!-- since: 0.9.0 -->
`followers(<object>)`

  Returns the list of things and players following object. You must control `<object>`.


::: seealso
- [FOLLOWING()]
- [follow]
- [unfollow]
:::
# following()
<!-- since: 0.9.0 -->
`following(<object>)`

  Returns the list of things and players that the object is following. You must control `<object>`.


::: seealso
- [FOLLOWERS()]
- [follow]
- [unfollow]
- [desert]
:::
# fraction()
<!-- since: 0.9.0 -->
`fraction(<number>[, <whole>])`

  This function returns a fraction representing the floating-point `<number>`, reduced to its
  lowest terms. Dividing the numerator by the denominator gives back exactly `<number>`.

  PennMUSH answers the *simplest* fraction within one part in 10^10 instead, which is not always
  the number you gave it; `fraction(pi())` is `348987/111086` there. Round `<number>` first if
  you want a simpler fraction than the one it names.

  If `<whole>` is true, and `<number>` is greater than 1.0 (or less than -1.0), the return value will be a whole number followed by the fraction representation of the decimal.

  Examples:
```sharp
think fraction(.75)
3/4
```

    > think fraction(pi())<br>
    3141593/1000000

    > think fraction(2)<br>
    2

    > think fraction(2.75)<br>
    11/4

    > think fraction(2.75, 1)<br>
    2 3/4
# fullname()
<!-- since: 0.9.0 -->
`fullname(<object>)`

  fullname() returns the full name of object `<object>`. It is identical to name() except that for exits, fullname() returns the complete exit name, including all aliases.

  Example:
```sharp
say fullname(south)
You say, "South;sout;sou;so;s"
```


::: seealso
- [NAME()]
- [ACCNAME()]
- [INAME()]
- [ALIAS()]
- [@name]
- [FULLALIAS()]
:::
# functions()
<!-- since: 0.9.0 -->
`functions([<type>])`

  Returns a space-separated list of the names of functions. If `<type>` is "local", only @functions are listed. If "builtin", only builtin functions. If "all" or omitted, both are returned.


::: seealso
- [LIST()]
- [CONFIG()]
- [@list]
:::
# get()
# xget()
<!-- since: 0.9.0 -->
`get(<object>/<attribute>)`<br>
`xget(<object>, <attribute>)`

  These functions return the string stored in an `<object>`'s `<attribute>` attribute, without evaluating it. You must be able to examine the attribute. get() and xget() are identical, apart from the argument separator.

    Example:
```sharp
&test me=This is [a test].
think get(me/test)
This is [a test].
```

  `<object>` can be an account's `#acct:<key>`, which [account()] returns. Its characters and staff with `players.view` read it; see [accounts attribute permissions].

    Example:
```sharp
think get(account(me)/XP)
10
```


::: seealso
- [HASATTR()]
- [VISIBLE()]
- [accounts attributes]
- [u()]
- [DEFAULT()]
- [UDEFAULT()]
:::
# getpids()
<!-- since: 0.9.0 -->
`getpids(<object>[/<attribute>])`

  Returns a space-separated list of semaphore queue process ids waiting on the given `<object>` and semaphore `<attribute>`. If `<attribute>` is not given, pids for all semaphores on the object are returned. You must control `<object>`, unless you are a Wizard or Royalty or have the See_Queue power.


::: seealso
- [@ps]
- [@wait]
- [LPIDS()]
- [PIDINFO()]
- [semaphores]
:::
# syntaxdiagnostics()
<!-- since: 0.9.0 -->
`syntaxdiagnostics(<object>/<attribute>[, function|command])`

  Reads stored softcode without evaluating it and returns a JSON array of parser diagnostics. Each
  diagnostic contains `severity`, `line`, `column`, and `message`; line and column numbers start at
  1. An empty array means the source is syntactically valid.

  If the type is omitted, the function infers it from the attribute's `FUNSYNTAX` or `CMDSYNTAX`
  flag. This checks syntax only; it does not prove that the code will succeed at runtime.

```sharp
&TOTAL me=add(1,2)
think syntaxdiagnostics(me/TOTAL,function)
```

  Output: `[]`, since the code parses.

::: seealso
- [@editor]
- [GET()]
- [attribute flags]
- [parenmatch()]
- [parenstr()]
:::
# grab()
# regrab()
# regrabi()
<!-- since: 0.9.0 -->
`grab(<list>, <pattern>[, <delimiter>])`<br>
`regrab(<list>, <regexp>[, <delimiter>[, <osep>]])`<br>
`regrabi(<list>, <regexp>[, <delimiter>])`

  These functions return the first word in `<list>` which matches the pattern. For grab(), `<pattern>` is a wildcard pattern ([WILDCARDS]). For regrab() and regrabi(), the pattern is a regular expression. regrabi() is case-insensitive. `<delimiter>` defaults to a space.

  Basically, this is a much more efficient way to do:<br>
`elements(<list>, match(<list>, <pattern>[, <delimiter>])[, <delimiter>])`<br>
  or the regular expression variation thereof.


::: seealso
- [GRABALL()]
- [element()]
- [EXTRACT()]
- [ELEMENTS()]
- [regmatch()]
:::
# graball()
# regraball()
# regraballi()
<!-- since: 0.9.0 -->
`graball(<list>, <pattern>[, <delim>[, <osep>]])`<br>
`regraball(<list>, <regexp>[, <delim>[, <osep>]])`<br>
`regraballi(<list>, <regexp>[, <delim>[, <osep>]])`

  These functions work identically to the grab() and regrab()/regrabi() functions, except they return all matches, not just the first: They return all words in the `<list>` which match `<pattern>`. If none match, an empty string is returned. `<delim>` defaults to a space, and `<osep>` defaults to `<delim>`.

  Examples:
```sharp
say graball(This is a test of a test,test)
You say, "test test"
say graball(This|is|testing|a|test,tes*,|)
You say, "testing|test"
say regraball(This is testing a test,s$)
You say, "This is"
```


::: seealso
- [element()]
- [GRAB()]
- [regmatch()]
:::
# grep()
# regrep()
# wildgrep()
# grepi()
# regrepi()
# wildgrepi()
# pgrep()
<!-- since: 0.9.0 -->
`grep(<object>, <attrs>, <substring>)`<br>
`wildgrep(<object>, <attrs>, <pattern>)`<br>
`regrep(<object>, <attrs>, <regexp>)`<br>
`grepi(<object>, <attrs>, <substring>)`<br>
`regrepi(<object>, <attrs>, <regexp>)`<br>
`wildgrepi(<object>, <attrs>, <pattern>)`<br>
`pgrep(<object>, <attrs>, <substring>)`

  These functions return a list of attributes on `<object>` containing `<substring>`, matching the wildcard `<pattern>`, or matching the regular expression `<regexp>`. `<attrs>` is a wildcard pattern for attribute names to search.

  Parsing _does_ occur before this function is invoked. Therefore, "special" characters will need to be escaped out.

  grep()/wildgrep()/regrep() are case-sensitive.<br>
  grepi()/wildgrepi()/regrepi() are case-insensitive.

  pgrep() works like grep(), but also checks attributes inherited from parents.


::: seealso
- [@grep]
- [LATTR()]
- [WILDCARDS]
:::
# gt()
<!-- since: 0.9.0 -->
`gt(<number1>, <number2>[, ... , <numberN>])`

  Takes two or more numbers, and returns 1 if and only if each number is greater than the number after it, and 0 otherwise.


::: seealso
- [GTE()]
- [LT()]
- [LTE()]
- [EQ()]
- [NEQ()]
- [LMATH()]
- [BETWEEN()]
- [FBETWEEN()]
:::
# gte()
<!-- since: 0.9.0 -->
`gte(<number1>, <number2>[, ... , <numberN>])`

  Takes two or more numbers, and returns 1 if and only if each number is greater than or equal to the number after it, and 0 otherwise.


::: seealso
- [GT()]
- [LT()]
- [LTE()]
- [EQ()]
- [NEQ()]
- [LMATH()]
:::
# hasattr()
# hasattrp()
# hasattrval()
# hasattrpval()
<!-- since: 0.9.0 -->
`hasattr(<object>[/<attribute>][, <attribute>])`<br>
`hasattrp(<object>[/<attribute>][, <attribute>])`<br>
`hasattrval(<object>[/<attribute>][, <attribute>])`<br>
`hasattrpval(<object>[/<attribute>][, <attribute>])`

  The hasattr*() functions check to see if `<object>` has a given attribute. They return #-1 if the object does not exist or the attribute can't be examined by the player. Otherwise, they return 1 if the attribute is present and 0 if it is not.

  hasattr() checks to see if `<attribute>` exists on `<object>` only.

  hasattrp() also checks for `<attribute>` on `<object>`'s parent/ancestor.

  hasattrval() only returns 1 if `<attribute>` exists and is non-empty. An "empty" attr is one containing a null value (if the empty_attrs config option is on), or one containing a single space (if the option is off).

  hasattrpval() is like hasattrval() but also checks parents.

  All four functions will also work with one argument in the form of `<object>`/`<attribute>`. A
  single argument carrying no `/` is `#-1 BAD ARGUMENT FORMAT TO <function>`.


::: seealso
- [VISIBLE()]
- [LATTR()]
:::
# hasflag()
<!-- since: 0.9.0 -->
`hasflag(<object>[/<attrib>], <flag>)`

  With no `<attrib>`, hasflag() returns 1 if `<object>` has the `<flag>` flag set. If `<attrib>` is specified, the attribute is checked for the `<flag>` attribute flag instead. If the flag is not present, 0 is returned.

  hasflag() will accept a full flag name ("Wizard") or a flag letter ("W"). You can check the flags of any object, whether you control them or not.

  Example:
```sharp
think hasflag(me, wizard)
1
```


::: seealso
- [ORFLAGS()]
- [ANDFLAGS()]
- [FLAGS()]
- [LFLAGS()]
- [attribute flags]
- [@flag]
- [HASPOWER()]
- [HASTYPE()]
- [ATTRLOCK()]
- [flags]
:::
# haspower()
<!-- since: 0.9.0 -->
`haspower(<object>, <power>)`

  Returns 1 if `<object>` has the named power, and 0 if it does not.

  You can check the powers of any object, whether you control it or not.


::: seealso
- [@power]
- [HASFLAG()]
- [HASDEPOWER()]
:::
# hasrole()
<!-- since: 0.9.0 -->
`hasrole(<object>, <role>[, <at least>])`

  Returns 1 if `<object>` holds the role named `<role>`, and 0 if not. `<role>` is the role's short name as @role/list shows it. An object holds `everyone`, the roles assigned to it, and, for a character linked to an account, the account's roles. A player that is not a guest also holds `player`, and #1 holds `god`.

  With `<at least>` true, it returns 1 if `<object>` holds `<role>` or any role of a higher priority. `<role>` may then also be a staff role the game does not have (`helper`, `moderator`, `guildmaster`, `architect`, `councilor` or `immortal`), at its built-in priority; any other unknown role is `#-1 NO SUCH ROLE`.

  You may ask only about an object whose roles you may see: yourself, and what you control. Staff may ask about anyone, and an object may ask about whoever its owner may. Otherwise the answer is `#-1 PERMISSION DENIED`. See [roles seeing].

  Examples:
```sharp
think hasrole(*Ariel, moderator)
1
think hasrole(*Ariel, royalty, 1)
1
```

::: seealso
- [ROLES()]
- [PERMISSION()]
- [@role]
- [BITTYPE()]
- [isapproved()]
- [roles]
:::
# hastype()
<!-- since: 0.9.0 -->
`hastype(<object>, <type list>)`

  Returns 1 if `<object>` belongs to one of the types given in `<type list>`, and 0 otherwise. Valid types are PLAYER, THING, ROOM, EXIT and GARBAGE. GARBAGE matches a `#<number>` that is free (see [garbage]).

  Example:
```sharp
@create Test Object
think hastype(test object, PLAYER EXIT)
0
think hastype(test object, PLAYER THING)
1
```


::: seealso
- [TYPES OF OBJECTS]
- [TYPE()]
:::
# hidden()
<!-- since: 0.9.0 -->
`hidden(<player|descriptor>)`

  If you can see hidden players, this function returns 1 if `<player>` (or the player connected to `<descriptor>`) is hidden, and 0 otherwise. If you cannot see hidden players, hidden() returns #-1.


::: seealso
- [@hide]
- [CLOAK()]
:::
# home()
<!-- since: 0.9.0 -->
`home(<object>)`

  Returns the object's 'home', where it is @link'd to. This is the home for a player or thing, the drop-to of a room, or source of an exit.


::: seealso
- [@link]
- [home]
- [LOC()]
- [WHERE()]
:::
# host()
# hostname()
<!-- since: 0.9.0 -->
`host(<player|descriptor>)`

  Returns the hostname a player is connected from, as shown on the wizard WHO. This may be more reliable that get(`<player>`/lastsite) if the player has multple connections from different locations, and the function is called with a descriptor argument.

  The caller can use the function on himself, but using on any other player requires privileged power such as Wizard, Royalty or SEE_ALL.

  hostname() is an alias for host().


::: seealso
- [Connection functions]
- [IPADDR()]
- [LPORTS()]
:::
# idle()
# idlesecs()
<!-- since: 0.9.0 -->
`idle(<player|descriptor>[, <precision>])`<br>
`idlesecs([<player|descriptor>[, <precision>]])`

  This function returns the number of seconds a player has been idle, much as WHO does. `<player name>` must be the full name of a player, or a player's dbref. You can also specify a `<descriptor>`, useful if a player is connected multiple times, or for connections which are still at the login screen. Players who are not connected have an idle time of "-1", as do dark wizards, when idle() is used on them by a non-priv'ed player.

  idlesecs() is the same as idle(), except that with no argument it returns your own idle time (that of your least idle connection).


::: seealso
- [Connection functions]
- [CONN()]
:::
# if()
# ifelse()
<!-- since: 0.9.0 -->
`if(<condition>, <true expression>[, <false expression>])`<br>
`ifelse(<condition>, <true expression>[, <false expression>])`

  These functions evaluate the `<condition>` and return `<true expression>` if the `<condition>` is true, or `<false expression>` (if provided) if the `<condition>` is false. Only the returned `<expression>` is evaluated. The two are the same function: PennMUSH requires all three arguments of ifelse(), RhostMUSH does not.

  In the expression that is evaluated, "#$" stands for the evaluated `<condition>`, unless a switch() around or inside it names its own `<string>`. The value is never evaluated as code. The branch also counts as a switch on the `<condition>` for stext(), %$0 and slev(). See [compatibility parser in case and if].

```sharp
> think if(abc,You typed #$.)
You typed abc.
```


::: seealso
- [boolean values]
- [switch()]
- [@if]
- [@break]
- [COND()]
:::
# iname()
<!-- since: 0.9.0 -->
`iname(<object>)`

  iname() returns the name of `<object>` as seen from inside it: its NAMEFORMAT evaluated with %0 the object's dbref and %1 its accented name, or the accented name when it has no NAMEFORMAT. You must control `<object>`, be See_All, or be inside it; otherwise it returns #-1 PERMISSION DENIED.


::: seealso
- [@nameformat]
- [@nameaccent]
- [NAME()]
- [FULLNAME()]
- [ACCNAME()]
- [CNAME()]
:::
# inc()
<!-- since: 0.9.0 -->
`inc(<integer>)`<br>
`inc(<string-ending-in-integer>)`

  inc() returns the integer plus 1. If given a string that ends in an integer, it increments only the final integer portion. That is:

  Examples:
```sharp
think inc(3)
4
```

    > think inc(hi3)<br>
    hi4

    > think inc(1.3.3)<br>
    1.3.4

  Note especially the last example, which will trip you up if you use floating point numbers with inc() and expect it to work like add().

  If the null_eq_zero @config option is on, using inc() on a string which does not end in an integer will return `<string>`1. When null_eq_zero is turned off, it will return an error.


::: seealso
- [DEC()]
- [ADD()]
- [SUB()]
:::
# index()
<!-- since: 0.9.0 -->
`index(<list>, <character>, <first>, <length>)`

  This function is similar to extract(), except that it requires four arguments, while extract() uses defaults for its arguments if they aren't given. The function returns `<length>` items starting from the `<first>` position. Trailing spaces are trimmed.

  Examples:
```sharp
say index(Cup of Tea | Mug of Beer | Glass of Wine, |, 2, 1)
You say, "Mug of Beer"
```

    > say index(%rtoy boat^%rblue tribble^%rcute doll^%rred ball,^,2,2)<br>
    You say, "<br>
    blue tribble^<br>
    cute doll"


::: seealso
- [EXTRACT()]
- [ELEMENTS()]
- [GRAB()]
:::
# insert()
# linsert()
<!-- since: 0.9.0 -->
`linsert(<list>, <position>, <new item>[, <delim>[, <osep>]])`

  If `<position>` is a positive integer, this inserts `<new item>` BEFORE the item at `<position>` from the left in `<list>`. That means that `<new item>` then becomes the `<position>`th element of `<list>`.

  If `<position>` is a negative integer, this inserts `<new item>` AFTER the item at the absolute value of `<position>` from the RIGHT in `<list>`. This is the same as reversing the list before inserting `<new item>`, and then reversing it again into correct order. For example, when `<position>` is -1, `<new item>` will be the last in the list; when `<position>` is -2, `<new item>` will be the second item from the right, and so on.

  If a `<delim>` is not given, a space is assumed. Null items are counted when determining position, as in 'items()'. `<osep>`, as in TinyMUX, separates the elements of the result; it defaults to `<delim>`.

  Examples:
```sharp
say linsert(This is a string,4,test)
You say, "This is a test string"
say linsert(one|three|four,2,two,|)
You say, "one|two|three|four"
say linsert(meep bleep gleep,-3,GOOP)
You say, "meep GOOP bleep gleep"
say insert(a|c,2,b,|,-)
You say, "a-b-c"
```

  insert() is an alias for linsert(), for backwards compatability.


::: seealso
- [LREPLACE()]
- [LDELETE()]
- [STRINSERT()]
:::
# isdaylight()
<!-- since: 0.9.0 -->
`isdaylight([<secs>[, <timezone>]])`

  Returns 1 if it's daylight savings in the specified timezone at the given time. Defaults to UTC (which never has daylight savings) and the current time if not specified.


::: seealso
- [timezones]
- [SECS()]
:::
# isapproved()
<!-- since: 0.9.0 -->
`isapproved(<object>)`

  Returns 1 if `<object>` is royalty or above, or holds the `approved` role (on itself or through its account), and 0 otherwise. A guest is never approved, whatever else is set on it.

  You may ask only about an object whose roles you may see: yourself, and what you control. Staff may ask about anyone, and an object may ask about whoever its owner may. Otherwise the answer is `#-1 PERMISSION DENIED`. See [roles seeing].

  `approved` is the engine's general "this character has cleared whatever bar this game sets for full participation" role. The engine ships the role and this predicate and deliberately ships no policy for what earns it; a game decides that and assigns the role however it likes, with `@role/assign <player>=approved`.

  Softcode and the server answer this question with the same code, so a game's `+`-verbs cannot drift from the engine's own checks. Games that want a different rule should wrap this in one function attribute and call that everywhere, rather than re-implementing the test.

  Example:
```sharp
think isapproved(me)
1
&FUN`IS`APPROVED #100=isapproved(%0)
```


::: seealso
- [HASROLE()]
- [@role assigning]
- [roles]
- [ACTIVITY()]
:::
# isint()
<!-- since: 0.9.0 -->
`isint(<string>)`

  Returns 1 if its argument is an integer, and 0 otherwise. Integers can begin with a '+' or '-' sign, but the rest of the string must be digits.


::: seealso
- [ISNUM()]
- [ISRAT()]
:::
# isnum()
<!-- since: 0.9.0 -->
`isnum(<string>)`

  This function returns 1 if `<string>` is a number, and 0 if it is not. Numbers can begin with a '-' sign (for negatives), but the rest of the characters in the string must be digits, and an optional decimal point.


::: seealso
- [ISINT()]
- [ISALPHA()]
- [ISRAT()]
:::
# isregexp()
<!-- since: 0.9.0 -->
`isregexp(<string>)`

  This function returns 1 if `<string>` is a valid regular expression, and 0 if it is not.


::: seealso
- [regexp]
:::
# isword()
<!-- since: 0.9.0 -->
`isword(<string>)`

  This function returns 1 if every character in `<string>` is a letter, or 0, if any character isn't a letter. Case does not matter.

# items()
<!-- since: 0.9.0 -->
`items(<list>, <delim>)`

  items() counts the number of items in a list using an arbitrary `<delim>`. Null items are counted, so:

`items(X|X,|)     => 2     (2 X items)`<br>
`items(X||X,|)    => 3     (2 X items and 1 null item)`<br>
`items(X X,%b)    => 2     (2 X items)`<br>
`items(X%b%bX,%b) => 3     (2 X items and 1 null item)`<br>
`items(,|)        => 1     (a single null item)`

   Another way to think about this is that items() counts the number of times `<delim>` appears in `<list>`, and adds 1.


::: seealso
- [WORDS()]
:::
# itemize()
# elist()
<!-- since: 0.9.0 -->
`itemize(<list>[, <delim>[, <conjunction>[, <punctuation>]]])`<br>
`elist(<list>[, <conjunction>[, <delim>[, <osep>[, <punctuation>]]]])`

  These functions take the elements of `<list>` (separated by `<delim>` or a space by default), and:<br>
   If there's just one, return it.<br>
   If there's two, return `<e1>` `<conjunction>` `<e2>`<br>
   If there's more than two, return `<e1>``<punc>` `<e2>``<punc>` ... `<conj>` `<en>`

  elist() uses `<osep>` after `<punc>`/`<conj>` instead of a space.<br>
  The default `<conjunction>` is "and", default punctuation is ",".<br>
  Examples:
```sharp
say itemize(eggs) * [itemize(eggs bacon)]
You say, "eggs * eggs and bacon"
say itemize(eggs bacon spam)
You say, "eggs, bacon, and spam"
say itemize(eggs bacon spam, ,&,;)
You say, "eggs; bacon; & spam"
```
# ibreak()
<!-- since: 0.9.0 -->
`ibreak([<level>])`

  The ibreak() function stops an iter() from running at the end of the current loop. When used in nested iter()s, you can give a `<level>` to specify how many iter()s to break from. iter() will stop evaluating at the end of the current loop, and NOT immediately after ibreak() is called.

  Examples:
```sharp
say iter(1 2 3 4 5,switch(%i0,3,ibreak())Test %i0!)
You say, "Test 1! Test 2! Test 3!"
```

    > say iter(1 2 3 4 5,switch(%i0,3,ibreak(),Test %i0!))<br>
    You say, "Test 1! Test 2! "

    > say iter(a b c, iter(1 2 3, switch(%i0%i1, 2c, ibreak(2), %$0)))<br>
    You say, "1a 2a 3a 1b 2b 3b 1c "


::: seealso
- [iter()]
- [ilev()]
- [CHAIN()]
- [inf()]
:::
# ipaddr()
<!-- since: 0.9.0 -->
`ipaddr(<player|descriptor>)`

  Returns the IP address of the connected player or descriptor. This may be more reliable than get(`<player>`/lastip) if the player has multple connections from different locations, and the function is called with a descriptor argument.

  The caller can use the function on himself, but using on any other player requires privileged power such as Wizard, Royalty or SEE_ALL.


::: seealso
- [Connection functions]
- [HOST()]
- [LPORTS()]
:::
# jiter()
<!-- since: 0.9.0 -->
`jiter(<attribute list>, <input>[, <osep>])`

  jiter() (juxtapositioned iteration) evaluates each attribute in the space-separated `<attribute list>` with the SAME `<input>` passed as %0, and returns the results side by side, joined by `<osep>` (default: one space).

  Where iter() and map() walk a list of data through one function, and chain() threads one value THROUGH a list of attributes (each step receiving the previous step's result), jiter() fans one input ACROSS a list of attributes: every step receives the original input. The classic use is computing the fields of a record from a single object.

  Each attribute is evaluated as by ufun(). Object names in the list may not contain spaces (use "me" or a dbref), since spaces separate the attributes.

  Example:
```sharp
> &FNAME me=name(%0)
> &FTYPE me=type(%0)
> say jiter(FNAME FTYPE, %#, |)
You say, "One|PLAYER"
```


::: seealso
- [CHAIN()]
- [MAP()]
- [iter()]
- [fold()]
- [u()]
:::
# last()
<!-- since: 0.9.0 -->
`last(<list>[, <delimiter>])`

  Returns the last element of a list. Elements in `<list>` are separated by `<delimiter>`, if given, or by a space if not.


::: seealso
- [FIRST()]
- [REST()]
- [BEFORE()]
- [AFTER()]
- [BUTLAST()]
:::
# lattrcmds()
<!-- since: 0.9.0 -->
`lattrcmds(<object>[/<pattern>])`

  Returns the names of the attributes on `<object>` that hold a $-command. `<pattern>` limits which attributes are looked at, as in lattr(). Only attributes you can read are listed.

  Example:
```sharp
&CMD.HELLO me=$hello:think Hello!
&NOTE me=Just text.
think lattrcmds(me/CMD.*)
CMD.HELLO
```

::: seealso
- [LCMDS()]
- [LATTR()]
- [user-defined commands]
:::
# lcmds()
<!-- since: 0.9.0 -->
`lcmds(<object>[/<pattern>][, <osep>[, <type>]])`

  Returns the patterns of the $-commands on `<object>`, in lower case. With `<type>` `^`, it returns the patterns of the ^-listens instead; `$` is the default. `<osep>` separates the patterns and defaults to a space. `<pattern>` limits which attributes are looked at, as in lattr(), and only attributes you can read count.

  Examples:
```sharp
&CMD.HELLO me=$Hello *:think Hello, %0!
&LISTEN.WAVE me=^* waves:think Someone waved.
think lcmds(me)
hello *
think lcmds(me, |, ^)
* waves
```

::: seealso
- [LATTRCMDS()]
- [LATTR()]
- [user-defined commands]
- [LISTCOMMANDS()]
:::
# nattr()
# nattrp()
# attrcnt()
# attrpcnt()
# regnattr()
# regnattrp()
<!-- since: 0.9.0 -->
`nattr(<object>[/<attribute pattern>])`<br>
`nattrp(<object>[/<attribute pattern>])`<br>
`regnattr(<object>[/<regexp>])`<br>
`regnattr(<object>, <regexp>)`<br>
`regnattrp(<object>[/<regexp>])`

  nattr() returns the number of attributes on `<object>` that you can see which match the given `<attribute pattern>`. It is considerably faster than words(lattr()) and doesn't suffer from buffer length constraints. It's designed primarily for statistical purposes. `<attribute pattern>` defaults to "*", which does not include branches in attribute trees; use "**" if you need to count attribute trees.

  regnattr() matches attribute names against the regular expression `<regexp>`. TinyMUX's form gives `<regexp>` as a second argument, so it may hold a `/`.

  nattrp() and regnattrp() also count matching attributes on the parent.

  attrcnt() and attrpcnt() are aliases for nattr() and nattrp() respectively.


::: seealso
- [LATTR()]
- [HASATTR()]
- [XATTR()]
- [WILDCARDS]
:::
# lcon()
<!-- since: 0.9.0 -->
`lcon(<object>[, <type>])`

  Returns a list of the dbrefs of objects which are located in `<object>`, the most recent arrival first.

  You can get the complete contents of any object you may examine, regardless of whether or not objects are dark. You can get the partial contents (obeying DARK/LIGHT/etc.) of your current location or the enactor (%#). You CANNOT get the contents of anything else, regardless of whether or not you have objects in it.

  When used on exits, this function returns #-1.

  For compatability with other codebases, a `<type>` can be given to limit the results. Valid `<type>`s are:<br>
    player             - equivalent to lplayers(`<object>`)<br>
    connect            - equivalent to lvplayers(`<object>`)<br>
    thing (or object)  - equivalent to lthings(`<object>`)<br>
    listen             - return only listening objects<br>
    puppet             - return only THINGs set PUPPET


::: seealso
- [LEXITS()]
- [LPLAYERS()]
- [LTHINGS()]
- [CON()]
- [NEXT()]
- [LVCON()]
- [ZLCON()]
:::
# lcstr()
# lcstr2()
<!-- since: 0.9.0 -->
`lcstr(<string>)`<br>
`lcstr2(<string>)`

  Returns `<string>` with all letters converted to lowercase.

  lcstr2() does the same thing, except that ansi colors and other markup are stripped.

  Example:
```sharp
say lcstr(Foo BAR bAz)
You say, "foo bar baz"
```


::: seealso
- [CAPSTR()]
- [UCSTR()]
:::
# ldelete()
<!-- since: 0.9.0 -->
`ldelete(<list>, <position(s)>[, <delimiter>[, <osep>]])`

  This function deletes the element(s) of `<list>` at the given `<position(s)>`. Elements of `<list>` are separated by `<delimiter>`, which defaults to a space. Null items are counted, as in 'items()'. Elements of `<position(s)>` must be numeric, and are always separated by a space, not by `<delimiter>`. Elements of the returned list are separated by `<osep>`, which defaults to the `<delimiter>`.

  If a `<position>` is negative, ldelete() counts backwards from the end of the list; a position of -1 deletes the last element, -2 the element before last, and so on.

  All position calculations are performed on the original list. That is, ldelete(a b c, -1 -1) will return "a b", not "a", and ldelete(a b c, -1 -2) returns "a", not "b".

  Examples:
```sharp
say ldelete(This is a long test string,4)
You say, "This is a test string"
say ldelete(lemon|orange|pear|apple,2 3,|)
You say, "lemon|apple"
say ldelete(foo bar baz boing,3,,%b~%b)
You say, "foo ~ bar ~ boing"
```


::: seealso
- [STRDELETE()]
- [REMOVE()]
- [INSERT()]
- [DELETE()]
:::
# ledit()
<!-- since: 0.9.0 -->
`ledit(<list>, <find>, <replace>[, <delimiter>[, <osep>]])`

  Replaces each element of `<list>` that matches an element of `<find>` with the element in the same position in `<replace>`. A match is exact, and case matters. An element of `<find>` with no element in that position of `<replace>` is replaced with nothing. Elements that match nothing are left as they are.

  All three lists are separated by `<delimiter>`, which defaults to a space. `<osep>` separates the result and defaults to `<delimiter>`.

  Examples:
```sharp
think ledit(apple banana lime plum, banana plum, yellow purple)
apple yellow lime purple
think ledit(a|b|c, b, , |, -)
a--c
think ledit(a b c, d, x)
a b c
```

::: seealso
- [EDIT()]
- [LREPLACE()]
- [LDELETE()]
:::
# left()
<!-- since: 0.9.0 -->
`left(<string>, <length>)`

  Returns the first `<length>` characters from `<string>`.


::: seealso
- [RIGHT()]
- [MID()]
- [LJUST()]
- [VAL()]
:::
# nslemit()
# lemit()
<!-- since: 0.9.0 -->
`lemit(<message>)`<br>
`nslemit(<message>)`

  lemit() emits a message in the caller's outermost room, as per @lemit.

  nslemit() like @nslemit.


::: seealso
- [@lemit]
- [REMIT()]
:::
# letq()
<!-- since: 0.9.0 -->
`letq([<reg1>, <value1>[, ... , <regN>, <valueN>], ]<expr>)`

  letq() saves the current values of the given q-`<reg>`isters, sets them to new `<value>`s, evaluates `<expr>` and then restores the saved registers. It does not restore registers that are not listed. None of the values can see the updated contents of the registers -- they are only visible to `<expr>`.

  It returns the result of `<expr>`.

  Examples:
```sharp
think setr(A, 1):[letq(A, 2, %qA)]:%qA
1:2:1
think setr(A, 1)[setr(B,1)]:[letq(A, 2, %qA[setr(B,2)])]:%qA%qB
11:22:12
```


::: seealso
- [setq()]
- [LISTQ()]
- [LOCALIZE()]
- [ulocal()]
- [R()]
:::
# lexits()
<!-- since: 0.9.0 -->
`lexits(<room>)`

  Returns a list of the dbrefs of exits in a room.

  You can get the complete exit list of any room you may examine, regardless of whether or not exits are dark. You can get the partial exit list (obeying DARK/LIGHT/etc.) of your current location or the enactor (%#). You CANNOT get the exit list of anything else, regardless of whether or not you have objects in it.


::: seealso
- [LCON()]
- [EXIT()]
- [NEXT()]
- [LVEXITS()]
:::
# ljust()
<!-- since: 0.9.0 -->
`ljust(<string>, <length>[, <fill>[, <truncate?>]])`

  This function returns `<string>`, padded with the string `<fill>` until it's `<length>` characters long. `<fill>` can be more than one character in length, and defaults to a single space.

  If `<string>` is longer than `<length>`, it will be returned unaltered, unless `<truncate?>` is true, in which case only the first `<length>` characters of `<string>` are returned. With the `mux_justify` @config option on, it is cut unless `<truncate?>` is 0, as TinyMUX's ljust() always cuts. See [compatibility config].

  Examples:
```sharp
say ljust(foo,6)
You say, "foo   "
```

    > say %r0[ljust(foo,6,-)]7%r01234567<br>
    You say, "<br>
    0foo---7<br>
    01234567"

    > say ljust(foo,12,=+)<br>
    You say, "foo=+=+=+=+="

    > say ljust(This is too long,9,,1)<br>
    You say, "This is t"


::: seealso
- [align()]
- [CENTER()]
- [RJUST()]
- [LEFT()]
- [LPAD()]
:::
# link()
<!-- since: 0.9.0 -->
`link(<object>, <destination>[, <preserve>])`

  This function links `<object>` to `<destination>`. While normally used on exits, it has all of the other capabilities of @link as well. It returns #-1 or 0 on failure, 1 on success. If the optional third argument is true, acts like @link/preserve.


::: seealso
- [@link]
- [OPEN()]
:::

`llocks()`
# lit()
<!-- since: 0.9.0 -->
`lit(<string>)`

  This function returns `<string>` literally - without even squishing spaces, and without evaluating *anything*. This can be useful for writing ASCII maps with spaces or whatever.

  It can be a bit tricky to get a literal string with spaces into an attrib, however, since spaces are usually squished in setting an attribute. This example illustrates how to make it work:

    > @va me=$test: think {[lit(near       far)]}<br>
    Set.<br>
    > ex me/va<br>
    VA [#1]: $test: think {[lit(near       far)]}<br>
    > test<br>
    near       far

  Leaving out the {}'s will not work in the above.


::: seealso
- [DECOMPOSE()]
- []]
:::
# lmath()
<!-- since: 0.9.0 -->
`lmath(<op>, <list>[, <delim>])`

  This function performs generic math operations on `<list>`, returning the result. Each element of the list is treated as one argument to an operation, so that lmath(`<op>`, 1 2 3) is equivalent to `<op>`(1, 2, 3). Using @function, one can easily write ladd, lsub, etc as per TinyMUSH.

  Supported `<op>`'s are:<br>
  add and band bor bxor dist2d dist3d div eq fdiv floordiv gt gte lt lte max mean median min mod modulo modulus mul nand neq nor or remainder stddev sub xor

  Examples:
```sharp
think lmath(add, 1|2|3, |)
6
```

    > think lmath(max, 1 2 3)<br>
    3

    > &FUN_FACTORIAL me=lmath(mul,lnum(1,%0))<br>
    > think u(fun_factorial,5)<br>
    120
# ln()
<!-- since: 0.9.0 -->
`ln(<number>)`

  Returns the natural log of `<number>`. This is equivalent to `log(<number>, e)`.


::: seealso
- [LOG()]
:::
# lnum()
<!-- since: 0.9.0 -->
`lnum([<number>])`<br>
`lnum(<start number>, <end number>[, <output separator>[, <step>]])`

  With one argument, lnum returns a list of numbers, from 0 to `<number - 1>`. For example, lnum(4) returns the list "0 1 2 3". This is useful for creating loops. With no argument, or an empty one, it returns nothing, as in TinyMUX.

  With two arguments, the numbers range from the first to the second argument. For example, lnum(1,4) => 1 2 3 4

  With three arguments, the output is separated by the separator given in the third argument. lnum(1,4,|) => 1|2|3|4

  A fourth argument dictates the step. By default, the step is 1.<br>
  lnum(1,10,%b,2) -> 1 3 5 7 9<br>
  lnum(0,10,%b,2) -> 0 2 4 6 8 10

# loc()
<!-- since: 0.9.0 -->
`loc(<object>)`

  For things and players, loc() returns the dbref of the object which contains `<object>`. For rooms, it returns the drop-to, if one is set, or #-1 otherwise. For exits, it returns the destination (the source is an exits home()). This will be #-1 for unlinked exits, #-2 for variable exits, and #-3 for exits @linked to "home".

  You must be able to examine `<object>`, or be near it, for this function to work. A special case exists when `<object>` is a player: As long as `<object>` is not set UNFINDABLE, and you are allowed to use the @whereis command, you can get `<object>`'s location.

  You can also get the location of the enactor using the %L substitution, whether you are near to/can examine it or not.


::: seealso
- [locate()]
- [RLOC()]
- [HOME()]
- [WHERE()]
- [RNUM()]
- [ROOM()]
- [@link]
- [UNFINDABLE]
- [@whereis]
- [FINDABLE()]
:::
# localize()
<!-- since: 0.9.0 -->
`localize(<code>)`

  localize() saves the q-registers, evaluates its argument, and restores the registers afterwards. It has the same effect as ulocal(), but doesn't require setting the code into an attribute.

  Examples:
```sharp
say setr(0, Outside)-[setr(0, Inside)]-%q0
You say, "Outside-Inside-Inside"
```

    > &INSIDE me=setr(0,Inside)<br>
    > say setr(0, Outside)-[ulocal(INSIDE)]-%q0<br>
    You say, "Outside-Inside-Outside"

    > say setr(0, Outside)-[localize(setr(0, Inside))]-%q0<br>
    You say, "Outside-Inside-Outside"


::: seealso
- [LETQ()]
- [setq()]
- [R()]
- [ulocal()]
- [UDEFAULT()]
:::
# lock()
<!-- since: 0.9.0 -->
`lock(<object>[/<locktype>][, <new value>])`

  lock() returns the text string equivalent of the @lock on `<object>`. `<locktype>` can be any valid switch for @lock ("Enter", "user:foo", etc) and defaults to "Basic". You must be able to examine the lock.

  If a `<new value>` is given, lock() attempts to change the lock as @lock would first. You must control the object.


::: seealso
- [LOCKING]
- [locktypes]
- [ELOCK()]
- [LOCKFLAGS()]
- [LLOCKFLAGS()]
- [LSET()]
- [LLOCKS()]
- [LOCKOWNER()]
- [LOCKFILTER()]
- [LOCKENCODE()]
:::
# llocks()
# locks()
<!-- since: 0.9.0 -->
`llocks([<object>])`<br>
`locks(<object>)`

`llocks() and locks() both list @locks set on <object>, including user-defined locks (prefixed with USER:)`

  If no object is given, llocks() returns all the predefined lock types available.

  Example:
```sharp
@lock me==me
@lock/use me==me
@lock/user:itsme me==me
th llocks(me)
Basic USER:ITSME Use
```


::: seealso
- [LOCK()]
- [LSET()]
- [LOCKFLAGS()]
- [LLOCKFLAGS()]
- [LOCKOWNER()]
:::
# lockflags()
<!-- since: 0.9.0 -->
`lockflags(<object>[/<locktype>])`<br>
`lockflags()`

  If an `<object>` is given, lockflags() returns a string consisting of the one-character abbreviations for all the lock flags on `<object>`'s `<locktype>` lock, or Basic lock if no locktype is given. You must be able to examine the lock.

  Given no arguments, this function returns a string consisting of all the flag letters the server knows.


::: seealso
- [LLOCKFLAGS()]
- [LSET()]
- [LOCK()]
- [LLOCKS()]
- [LOCKOWNER()]
- [@lset]
- [LOCKING]
- [LOCKS()]
:::
# llockflags()
<!-- since: 0.9.0 -->
`llockflags(<object>[/<locktype>])`<br>
`llockflags()`

  If an `<object>` is given, llockflags() returns a space-separated list of the lock flags on `<object>`'s `<locktype>` lock, or Basic lock if no locktype is given. You must be able to examine the lock.

  Given no arguments, this function returns a space-separated list of all the names of all lock flags known to the server.


::: seealso
- [LOCKFLAGS()]
- [LSET()]
- [LOCK()]
- [LLOCKS()]
- [LOCKOWNER()]
- [@lset]
- [LOCKS()]
:::
# lockowner()
<!-- since: 0.9.0 -->
`lockowner(<object>[/<locktype>])`

  This function returns the dbref of the executor who set the `<locktype>` lock on `<object>`, or the Basic lock if no `<locktype>` is given. You must be able to examine the lock. Legacy locks with an unknown creator return `#-1`; absent or inaccessible locks return `#-1 NO SUCH LOCK`.


::: seealso
- [LOCKFLAGS()]
- [LLOCKFLAGS()]
- [LSET()]
- [LOCK()]
- [LLOCKS()]
- [LOCKING]
- [LOCKS()]
- [OWNER()]
:::
# listset()
<!-- since: 0.9.0 -->
`listset(<list>,<position>,<replacement>[,<input delimiter>[,<output delimiter>]])`

  Replaces the item at the one-based position in a list. Delimiters default to a space; the output delimiter defaults to the input delimiter. For example, `listset(a b c,2,x)` returns `a x c`.

  List replacement uses `listset()`. `lset()` sets lock flags.

::: seealso
- [LREPLACE()]
- [LSET()]
:::
# lset()
<!-- since: 0.9.0 -->
`lset(<object>/<locktype>,[!]<flag>)`

  This function sets or clears flags on locks and returns an empty string. It requires side effects to be enabled.

  See [@lset] for more information on what flags are available.


::: seealso
- [LOCKFLAGS()]
- [LLOCKFLAGS()]
- [LOCK()]
- [LOCKOWNER()]
- [@lset]
- [LISTSET()]
- [LOCKS()]
:::
# log()
<!-- since: 0.9.0 -->
`log(<number>[, <base>])`

  Returns the logarithm (base 10, or the given base) of `<number>`. `<base>` can be a floating-point number, or 'e' for the natural logarithm.


::: seealso
- [LN()]
- [EXP()]
:::
# lpad()
<!-- since: 0.9.0 -->
`lpad(<string>, <width>[, <fill>])`

  Puts `<string>` at the left of a field `<width>` characters wide, as TinyMUX's lpad() does. The `<fill>` pattern, a space by default, repeats across the whole field from its first character, so the fill after `<string>` carries on from where the pattern is at that column rather than starting again as ljust() does. A `<string>` wider than the field is returned whole, whatever `mux_justify` says.

  Examples:
```sharp
think -[lpad(foo,6)]-
-foo   -
think lpad(foo,12,=+)
foo+=+=+=+=+
```

::: seealso
- [LJUST()]
- [RPAD()]
- [CPAD()]
:::
# lparent()
<!-- since: 0.9.0 -->
`lparent(<object>)`

  This function returns a list consisting of `<object>`'s dbref (as per num()), the dbref of its parent, grandparent, greatgrandparent, etc. The list will not, however, show parents of objects which the player is not privileged to examine. Ancestor objects are not included.


::: seealso
- [PARENT()]
- [lsearch()]
- [parent]
- [ANCESTORS]
- [@parent]
- [PARENTS()]
:::
# lplayers()
<!-- since: 0.9.0 -->
`lplayers(<object>)`

  This function returns the dbrefs of all players, connected or not, in `<object>`. DARK wizards aren't listed to mortals or those without the see_all power. You must be in `<object>` or control it to use this function.


::: seealso
- [LVPLAYERS()]
- [LCON()]
- [LTHINGS()]
- [NPLAYERS()]
- [XPLAYERS()]
:::
# lthings()
# lobjects()
<!-- since: 0.9.0 -->
`lthings(<object>)`

  This function returns the dbrefs of all things, dark or not, in `<object>`. You must be in `<object>` or control it to use this function.


::: seealso
- [LVTHINGS()]
- [LCON()]
:::
# lpos()
<!-- since: 0.9.0 -->
`lpos(<string>, <character>)`

  This function returns a list of the positions where `<character>` appears in `<string>`, with the first character of the string being 0. Note that this differs from the pos() function, but is consistent with other string functions like mid() and strdelete().

  If `<character>` is a null argument, space is used. If `<character>` is not found anywhere in `<string>`, an empty list is returned.

  Example:
```sharp
say lpos(a-bc-def-g, -)
You say, "1 4 8"
```


::: seealso
- [POS()]
- [MEMBER()]
- [element()]
- [WORDPOS()]
:::
# lrand()
<!-- since: 0.9.0 -->
`lrand(<low>, <high>, <count>[, <osep>])`

  Returns `<count>` random whole numbers from `<low>` to `<high>`, both included, separated by `<osep>` (a space by default). At most 8,000 numbers are returned. The result is empty when `<count>` is less than 1 or `<low>` is greater than `<high>`.

  Examples:
```sharp
think lrand(1, 6, 3)
4 1 6
think lrand(5, 5, 3, |)
5|5|5
```

::: seealso
- [DIE()]
- [RAND()]
- [DISTRIBUTE()]
:::
# lstats()
# stats()
<!-- since: 0.9.0 -->
`lstats([<player>])`

  This function returns the breakdown of objects in the database, in a format similar to "@stats". If `<player>` is "all" (the default), a breakdown is done for the entire database. Otherwise, the breakdown is returned for that particular player.

  Only wizards and those with the Search power can LSTATS() other players. For the whole database the list returned is in the format:<br>
  `<Total objects>` `<Rooms>` `<Exits>` `<Things>` `<Players>` `<Garbage>`<br>
  For a single player the garbage column is omitted:<br>
  `<Total objects>` `<Rooms>` `<Exits>` `<Things>` `<Players>`

  PennMUSH's own help lists six columns for both forms, but fun_lstats prints the garbage column
  only for the whole database; SharpMUSH follows the code. Garbage is the free numbers (see
  [garbage]), and the whole database's total counts them.

  stats() is an alias for lstats().

::: seealso
- [lsearch()]
:::
# lt()
<!-- since: 0.9.0 -->
`lt(<number1>, <number2>[, ... , <numberN>])`

  Takes two or more numbers, and returns 1 if and only if each number is less than the number after it, and 0 otherwise.

  Examples:
```sharp
th lt(1,2)
1
th lt(1,2,3)
1
th lt(1,3,2)
0
```


::: seealso
- [LTE()]
- [GT()]
- [GTE()]
- [LNUM()]
- [LMATH()]
- [BETWEEN()]
:::
# lte()
<!-- since: 0.9.0 -->
`lte(<number1>, <number2>[, ... , <numberN>])`

  Takes two or more numbers, and returns 1 if and only if each number is less than or equal to the number after it, and 0 otherwise.


::: seealso
- [LT()]
- [GT()]
- [GTE()]
- [LNUM()]
- [LMATH()]
:::
# lvcon()
<!-- since: 0.9.0 -->
`lvcon(<object>)`

  This function returns the dbrefs of all objects that are inside `<object>` and visible (non-dark). You must be in `<object>` or control it to use this function.


::: seealso
- [LCON()]
- [LVPLAYERS()]
- [LVTHINGS()]
- [LVEXITS()]
- [LVOBJECTS()]
- [NCON()]
- [XCON()]
:::
# lvexits()
<!-- since: 0.9.0 -->
`lvexits(<room>)`

  This function returns the dbrefs of all visible (non-dark) exits from `<room>`. You must be in the room or control it to use this function.


::: seealso
- [LEXITS()]
- [LVCON()]
- [LVPLAYERS()]
- [LVTHINGS()]
- [LVOBJECTS()]
- [NEXITS()]
- [XEXITS()]
:::
# lvplayers()
<!-- since: 0.9.0 -->
`lvplayers(<object>)`

  This function returns the dbrefs of all connected and non-dark players in an object. You must be in the object or control it to use this function.


::: seealso
- [LPLAYERS()]
- [LVCON()]
- [LVTHINGS()]
- [LVEXITS()]
- [LVOBJECTS()]
- [NPLAYERS()]
- [XPLAYERS()]
:::
# lvthings()
# lvobjects()
<!-- since: 0.9.0 -->
`lvthings(<object>)`

  This function returns the dbrefs of all non-dark things inside an object. You must be in the object or control it to use this function.


::: seealso
- [LTHINGS()]
- [LVPLAYERS()]
- [LVCON()]
- [LVEXITS()]
:::
# lwho()
# lwhoid()
<!-- since: 0.9.0 -->
`lwho([<viewer>[, <status>]])`<br>
`lwhoid([<viewer>[, <status>]])`

  lwho() returns a list of the dbref numbers for all currently-connected players. When mortals use this function, the dbref numbers of hidden wizards or royalty do NOT appear on the dbref list.

  If a `<viewer>` is given, and used by a See_All object, lwho() returns the output of lwho() from `<viewer>`'s point of view.

  `<status>` can be used to include "#-1" dbrefs for unconnected ports, and must be one of "all", "online" (the default) or "offline". It is primarily useful when using a `<status>` with lports(), to make the dbrefs and ports match up. Only See_All players can see offline dbrefs.

  lwhoid() returns a list of objid's instead.

  With the `mux_arguments` @config option on, as after a TinyMUX import, lwho() with one argument is TinyMUX's: a true argument lists each connection as `#<dbref>:<descriptor>` for a See_All player, and a false one lists what lwho() does.


::: seealso
- [MWHO()]
- [NMWHO()]
- [XWHO()]
- [LPORTS()]
:::
# max()
<!-- since: 0.9.0 -->
`max(<number1>[, ... , <numberN>])`

  This function returns the largest number in its list of arguments. It can take any number of arguments.


::: seealso
- [MIN()]
- [LMATH()]
- [BOUND()]
- [ALPHAMAX()]
:::
# avg()
# mean()
<!-- since: 0.9.0 -->
`mean(<number1>[, ... , <numberN>])`

  Returns the mean (arithmetic average) of its arguments.

  avg() is an alias for mean(), for Rhost compatibility.


::: seealso
- [MEDIAN()]
- [STDDEV()]
- [LMATH()]
- [ladd()]
:::
# median()
<!-- since: 0.9.0 -->
`median(<number>[, ... , <numberN>])`

  Returns the median (the middlemost numerically) of its arguments.


::: seealso
- [AVG()]
- [STDDEV()]
- [LMATH()]
- [LIMATH()]
- [MEAN()]
:::
# member()
<!-- since: 0.9.0 -->
`member(<list>, <word>[, <delimiter>])`

  member() returns the position where `<word>` first occurs in `<list>`. If `<word>` is not present in `<list>`, it returns 0. Elements of `<list>` are `<delimiter>`-separated, or space-separated if no `<delimiter>` is given.

  member() is case-sensitive, and does not perform wildcard matching. If you need to do a wildcard match, use match(). To compare two strings (instead of a word and list elements), consider comp().


::: seealso
- [element()]
- [GRAB()]
- [COMP()]
- [STRMATCH()]
- [NUMMEMBER()]
- [totmember()]
:::
# merge()
<!-- since: 0.9.0 -->
`merge(<string1>, <string2>, <characters>)`

  This function merges `<string1>` and `<string2>`, depending on `<characters>`. If a character in `<string1>` is the same as one in `<characters>`, it is replaced by the character in the corresponding position in `<string2>`. The two strings must be of the same length.

  Example:
```sharp
say merge(AB--EF,abcdef,-)
You say, "ABcdEF"
```

  Spaces need to be treated specially. An empty argument is considered to equal a space, for `<characters>`.

  Example:
```sharp
say merge(AB[space(2)]EF,abcdef,)
You say, "ABcdEF"
```


::: seealso
- [SPLICE()]
- [TR()]
:::
# message()
<!-- since: 0.9.0 -->
`message(<recipients>, <message>, [<object>/]<attribute>[, <arg0>[, ... , <arg9>][, <switches>]])`

  message() is the function form of @message/silent, and sends a message, formatted through an attribute, to a list of objects. See [@message] for more information.

  `<switches>` is a space-separated list of one or more of "nospoof", "spoof", "oemit", "remit", "say", "pose", "semipose" and "emit", and makes message() behaviour as per @message/`<switches>`. For backwards-compatability reasons, all ten `<arg>` arguments must be given (even if empty) to use `<switches>`.

  Examples:
```sharp
&formatter #123
think message(me, Default> foo bar baz, #123/formatter, foo bar baz)
Foo Bar Baz
&formatter #123=Formatted> [iter(%0,capstr(%i0))]
think message(me, Default> foo bar baz, #123/formatter, foo bar baz)
Formatted> Foo Bar Baz
```

  > think message(here, default, #123/formatter, backwards compatability is annoying sometimes,,,,,,,,,,remit)<br>
  Formatted> Backwards Compatability Is Annoying Sometimes


::: seealso
- [@message]
- [OEMIT()]
- [REMIT()]
- [speak()]
:::
# mid()
<!-- since: 0.9.0 -->
`mid(<string>, <first>, <length>)`

  mid() returns `<length>` characters from `<string>`, starting from the `<first>` character. If `<length>` is positive, it counts forwards from the `<first>` character; for negative `<length>`s, it counts backwards. Note that the first character in `<string>` is numbered 0, not 1.

  Examples:
```sharp
say mid(testing, 2, 2)
You say, "st"
say mid(testing, 2, -2)
You say, "es"
```


::: seealso
- [LEFT()]
- [RIGHT()]
- [STRDELETE()]
- [creplace()]
- [DELETE()]
- [ELEMENTPOS()]
:::
# min()
<!-- since: 0.9.0 -->
`min(<number1>[, ... , <numberN>])`

  This function returns the smallest number in its list of arguments. It can take any number of arguments.


::: seealso
- [MAX()]
- [LMATH()]
- [BOUND()]
- [ALPHAMIN()]
:::
# mod()
# modulo()
# modulus()
# remainder()
<!-- since: 0.9.0 -->
`modulo(<number>, <number>[, ..., <numberN>])`<br>
`remainder(<number>, <number>[, ..., <numberN>])`

  remainder() returns the remainder of the integer division of the first number by the second (and subsequent) number(s) (ie, the remainder from calling div() with the same arguments).

  modulo() returns the modulo of the given numbers (from calling floordiv() with the same arguments).

  For positive numbers, these are the same, but they may be different for negative numbers:

     modulo(13,4)       ==>  1      and     remainder(13,4)    ==>  1<br>
     modulo(-13,4)      ==>  3      but     remainder(-13,4)   ==>  -1<br>
     modulo(13,-4)      ==>  -3     but     remainder(13,-4)   ==>  1<br>
     modulo(-13,-4)     ==>  -1     and     remainder(-13,-4)  ==>  -1

  remainder()s result always has the same sign as the first argument. modulo()s result always has the same sign as the second argument.

  mod() and modulus() are aliases for modulo().


::: seealso
- [DIV()]
- [LMATH()]
:::
# money()
<!-- since: 0.9.0 -->
`money(<integer>)`<br>
`money(<object>)`

  SharpMUSH does not track money, so money() always returns `#-1 NOT SUPPORTED` and tells you so. In PennMUSH it returns the name of an amount of money, or the pennies `<object>` holds. See [compatibility economy].

  Example:
```sharp
> think money(me)
#-1 NOT SUPPORTED
```


::: seealso
- [score]
- [@cost]
- [COSTS]
- [MONEY]
:::
# mtime()
# msecs()
<!-- since: 0.9.0 -->
`mtime(<object>[, <utc?>])`<br>
`mtime(<object>/<attribute>[, <utc?>])`<br>
`msecs(<object>[, <precision>])`<br>
`msecs(<object>/<attribute>[, <precision>])`

  mtime() returns the date and time that one of `<object>`'s attributes or locks was last added, deleted, or modified. The time returned is in the server's local timezone, unless `<utc?>` is true, in which case the time is in the UTC timezone.

  msecs() returns the time as the number of seconds since the epoch.

  Every type of object, players included, has a modification time. You must be able to examine `<object>`; otherwise both return #-1 PERMISSION DENIED.

  Given `<object>`/`<attribute>`, both return when that attribute's value was last set. The attribute is found as get() finds it, parents included, and you need only be able to read it. A missing attribute returns #-1 NO SUCH ATTRIBUTE. An attribute with no recorded time returns nothing: a branch above other attributes that holds no value of its own (never set, or cleared), or one written before attributes kept their times.

```sharp
&NOTE me=hello
think msecs(me/NOTE)
```

  Output: the number of seconds since the epoch at which NOTE was set.


::: seealso
- [CTIME()]
- [time()]
- [SECS()]
- [CONVTIME()]
- [CONVSECS()]
- [CACHE()]
:::
# mudname()
# mudurl()
<!-- since: 0.9.0 -->
`mudname()`<br>
`mudurl()`

  These functions return the name of the MUSH and the MUSH's website address, as set in the 'mud_name' and 'mud_url' @config options.

  Example:
```sharp
say mudname()
You say, "TestMUSH"
say mudurl()
You say, "http://www.testmush.com"
```


::: seealso
- [CONFIG()]
:::
# mul()
<!-- since: 0.9.0 -->
`mul(<number1>[, <number2>, ... , <numberN>])`

  Returns the product of some numbers. As in TinyMUX, a single number is returned as it is: `mul(3)` is 3.


::: seealso
- [LMATH()]
- [DIV()]
:::
# mwho()
# mwhoid()
<!-- since: 0.9.0 -->
`mwho()`<br>
`mwhoid()`

  mwho() returns a list of the dbref numbers for all current-connected, non-hidden players. It's exactly the same as lwho() used by a mortal, and is suitable for use on privileged global objects who need an unprivileged who-list. In some cases, lwho(`<viewer>`) may be preferable to mwho(), as it includes hidden players for `<viewer>`s who can see them.

  mwhoid() returns a list of objids instead.


::: seealso
- [LWHO()]
- [NMWHO()]
:::
# alias()
# fullalias()
<!-- since: 0.9.0 -->
`alias(<object>[, <new alias>])`<br>
`fullalias(<object>)`

  alias() returns the first of `<object>`'s aliases. fullalias() returns all the aliases set for `<object>`. Note that, while any object can have an alias set, they are only meaningful for players and exits.

  With two arguments, alias() attempts to change the alias for `<object>` to `<new alias>`, as per @alias.

  Examples:
```sharp
ex *Noltar/ALIAS
ALIAS [#7$v]: $;No;Nol;Noli;Nolt
say alias(*Noltar)
You say, "$"
say fullalias(*Noltar)
You say, "$;No;Nol;Noli;Nolt"
```


::: seealso
- [FULLNAME()]
:::
# name()
<!-- since: 0.9.0 -->
`name(<object>[, <new name>])`

  name() returns the name of object `<object>`. For exits, name() returns only the displayed name of the exit.

  With two arguments, name() attempts to rename `<object>` to `<new name>`, as per @name.


::: seealso
- [FULLNAME()]
- [ACCNAME()]
- [INAME()]
- [ALIAS()]
- [MONIKER()]
- [@aname]
- [@name]
- [CNAME()]
- [NAMELIST()]
:::
# moniker()
# cname()
<!-- since: 0.9.0 -->
`moniker(<object>)`

  Returns `<object>`'s accented name, with the color template from its @moniker applied. moniker() always returns the colored name, even if monikers are disabled via @config.


::: seealso
- [monikers]
- [@moniker]
- [NAME()]
- [MONIKER()]
- [INAME()]
- [ACCNAME()]
:::
# moon()
<!-- since: 0.9.0 -->
`moon([<seconds>[, <numeric>]])`

  Describes the phase of the moon at `<seconds>` (a time as secs() gives it), or now. The answer is one of these, with the percentage of the moon that is lit:

- `The Moon is New`
- `The Moon is Waxing Crescent (12% of Full)`
- `The Moon is Waxing Half (50% of Full)`
- `The Moon is Waxing Gibbous (80% of Full)`
- `The Moon is Full`
- `The Moon is Waning Gibbous (80% of Full)`, and so on back to New.

  With `<numeric>` true, it returns just the percentage, positive while the moon is waxing and negative while it is waning.

  The phase is worked out as RhostMUSH does, from where the sun and moon are twelve hours after `<seconds>`; it is waxing when more is lit a further half day on. Over 99.4% lit is Full, under 0.5% is New, and between 49.7% and 50.3% is Half.

  Examples:
```sharp
think moon(947172800)
The Moon is New
think moon(948382400)
The Moon is Full
think moon(999999999)
The Moon is Waning Gibbous (72% of Full)
think moon(948000000, 1)
74
```

::: seealso
- [SECS()]
- [TIME()]
:::
# namelist()
<!-- since: 0.9.0 -->
`namelist(<player-list>[, [<object>/]<attribute>])`

  namelist() takes a list of players of the form used by the page command and returns a corresponding list of dbrefs. Invalid and ambiguous names return the dbrefs #-1 and #-2, respectively.

  If an `<object>`/`<attribute>` is given, the specified attribute will be called once for each invalid name, with the name as %0 and the dbref returned (#-1 for an unmatched name, #-2 for an ambiguous one) as %1.

  Example:
```sharp
&test me=pemit(%#,Bad name "%0")
say namelist(#1 Javelin "ringo spar" bogus, test)
Bad name "bogus"
You say, "#1 #7 #56 #-1"
```


::: seealso
- [NAMEGRAB()]
- [NAME()]
- [locate()]
- [NUM()]
- [PMATCH()]
- [NAMEGRABALL()]
:::
# namegrab()
# namegraball()
<!-- since: 0.9.0 -->
`namegrab(<dbref list>, <name>[, <delimiter>])`<br>
`namegraball(<dbref list>, <name>[, <delimiter>])`

  The namegrab() function returns the first dbref in the list that would match `<name>` as if you were checking num() or locate(). An exact match has priority over partial matches.

  namegraball() returns all dbrefs whose names would be matched by `<name>`.

  Examples: #0 = Room Zero, #1 = One, #2 = Master Room<br>
    > say namegrab(#0 #1 #2,room)<br>
    You say, "#0"<br>
    > say namegrab(#0 #1 #2,master room)<br>
    You say, "#2"<br>
    > say namegraball(#0 #1 #2,room)<br>
    You say, "#0 #2"


::: seealso
- [NAMELIST()]
- [locate()]
:::
# nand()
# ncand()
# cnand()
<!-- since: 0.9.0 -->
`nand(<boolean1>[, ... , <booleanN>])`<br>
`ncand(<boolean1>[, ... , <booleanN>])`<br>
`cnand(<boolean1>[, ... , <booleanN>])`

  These functions return 1 if at least one of their arguments are false, and 0 if all are true. nand() always evaluates all of its arguments, while ncand() stops evaluating after the first false value. cnand() is a SharpMUSH spelling of ncand(), for code written against servers that name the cancelling form that way; PennMUSH has no cnand().

  Equivalent to not(and()) and not(cand()), but more efficient.


::: seealso
- [LMATH()]
- [AND()]
- [OR()]
- [NOR()]
:::
# nearby()
<!-- since: 0.9.0 -->
`nearby(<object 1>, <object 2>)`

  Returns 1 if `<object 1>` is "nearby" `<object 2>`, and 0 otherwise. "Nearby" means the objects are in the same location, or that one is located inside the other. You must control at least one of the objects; if you don't, or if one of the objects can't be found, nearby() returns #-1.


::: seealso
- [locate()]
- [FINDABLE()]
:::
# neq()
<!-- since: 0.9.0 -->
`neq(<number1>, <number2>[, ... , <numberN>])`

  Returns 0 if all the given `<number>`s are the same, and 1 otherwise. Basically the same as `[not(eq(<number1>, <number2>[, ... , <numberN>]))]` but more efficient.


::: seealso
- [EQ()]
- [NOT()]
- [LMATH()]
- [GT()]
- [GTE()]
:::
# next()
<!-- since: 0.9.0 -->
`next(<object>)`

  If `<object>` is an exit, then next() will return the next exit in `<object>`'s source room. If `<object>` is a thing or a player, then next() will return the next object in the contents list of `<object>`'s location. Otherwise, it returns a #-1. #-1 is also used to denote that there are no more exits or objects after `<object>`.

  You can get the complete contents of any container you may examine, regardless of whether or not objects are dark. You can get the partial contents (obeying DARK/LIGHT/etc.) of your current location or the enactor (%#). You CANNOT get the contents of anything else, regardless of whether or not you have objects in it. These rules apply to exits, as well.


::: seealso
- [LCON()]
- [LEXITS()]
- [CON()]
- [EXIT()]
:::
# nextdbref()
<!-- since: 0.9.0 -->
`nextdbref()`

  This function returns the dbref the next object @created (or @dug, or @opened, or @pcreated, etc.) will have: the free number that has waited longest, once it is due, or else the next unused one (see [garbage]).


::: seealso
- [@stats]
- [LSTATS()]
- [LASTCREATE()]
:::
# nor()
# ncor()
<!-- since: 0.9.0 -->
`nor(<boolean1>[, ... , <booleanN>])`<br>
`ncor(<boolean1>[, ... , <booleanN>])`

  These functions return 1 if all their arguments are false, and 0 if any are true. nor() always evaluates all arguments, while ncor() stops evaluating after the first true value.

  Equivalent to not(or()) and not(cor()), but more efficient.


::: seealso
- [AND()]
- [OR()]
- [XOR()]
- [NOT()]
- [NAND()]
- [LMATH()]
:::
# not()
<!-- since: 0.9.0 -->
`not(<boolean>)`

  not() returns 1 if `<boolean>` is false, and 0 if it's true.

  The definition of truth and falsehood depends on configuration settings; see [boolean values] for details.


::: seealso
- [Boolean functions]
- [T()]
- [AND()]
- [OR()]
- [NOR()]
- [XOR()]
:::
# num()
<!-- since: 0.9.0 -->
`num(<object>)`

  Returns the dbref number of `<object>`. `<object>` must reference a valid object, as per [MATCHING].


::: seealso
- [locate()]
- [RNUM()]
- [PMATCH()]
- [ISDBREF()]
- [NAMELIST()]
- [OBJID()]
:::
# nvcon()
# ncon()
<!-- since: 0.9.0 -->
`ncon(<object>)`<br>
`nvcon(<object>)`

  These functions return a the number of objects inside `<object>`. They are identical to words(lcon(`<object>`)) and words(lvcon(`<object>`)), respectively, but are more efficient and do not suffer from buffer constraints.


::: seealso
- [NVEXITS()]
- [NVPLAYERS()]
- [XVCON()]
- [LCON()]
- [LVCON()]
:::
# nvexits()
# nexits()
<!-- since: 0.9.0 -->
`nexits(<room>)`<br>
`nvexits(<room>)`

  These functions return a count of the exits in a room. They are equivalent to words(lexits(`<room>`)) and words(lvexits(`<room>`)) respectively, though are more efficient, and don't suffer from buffer constraints.


::: seealso
- [NVCON()]
- [NVPLAYERS()]
- [XVEXITS()]
- [LEXITS()]
- [LVEXITS()]
:::
# nvplayers()
# nplayers()
<!-- since: 0.9.0 -->
`nplayers(<object>)`<br>
`nvplayers(<object>)`

  These functions return a count of the players in `<object>`. They are equivalent to words(lplayers(`<object>`)) and words(lvplayers(`<object>`)) respectively, though are more efficient and do not suffer from buffer constraints.


::: seealso
- [NVCON()]
- [NVEXITS()]
- [XVPLAYERS()]
- [LPLAYERS()]
- [LVPLAYERS()]
:::
# nvthings()
# nthings()
# nobjects()
# nvobjects()
<!-- since: 0.9.0 -->
`nthings(<object>)`<br>
`nvthings(<object>)`

  These functions return a count of the things in a container. They are equivalent to words(lthings(`<object>`)) and words(lvthings(`<object>`)) respectively, though are more efficient and do not suffer from buffer constraints.


::: seealso
- [NVCON()]
- [NVEXITS()]
- [XVTHINGS()]
- [LTHINGS()]
- [LVTHINGS()]
:::
# nmwho()
# nwho()
<!-- since: 0.9.0 -->
`nwho([<viewer>])`<br>
`nmwho()`

  nwho() returns a count of all currently-connected players. When mortals use this function, hidden players are NOT counted. See_All players can specify a `<viewer>` to get a count of the number of players that `<viewer>` can see is online.

  nmwho() returns a count of all currently connected, non-hidden players. It's exactly the same as nwho() used by a mortal, and is suitable for use on privileged global objects that always need an unprivileged count of who is online.

  These functions are equivalent to `words(lwho([<viewer>]))` and `words(mwho())`, but are more efficient, and don't suffer from buffer constraints.


::: seealso
- [LWHO()]
- [MWHO()]
- [XWHO()]
:::
# obj()
# %o
<!-- since: 0.9.0 -->
`obj(<object>)`

  Returns the objective pronoun - him/her/it - for an object. The %o substitution will return the objective pronoun of the enactor.


::: seealso
- [SUBJ()]
- [POSS()]
- [APOSS()]
:::
# objeval()
<!-- since: 0.9.0 -->
`objeval(<object>, <expression>)`

  Allows you to evaluate `<expression>` from the viewpoint of `<object>`. If side-effect functions are enabled, you must control `<object>`; if not, you must either control `<object>` or have the see_all power. If `<object>` does not exist or you don't meet one of the criterion, the expression evaluates with your privileges.


::: seealso
- [S()]
- [OBJEVALS()]
- [@force]
- [s-function]
- [SUBEVAL()]
:::
# objevals()
<!-- since: 0.9.0 -->
`objevals(<object>, <text>)`

  Evaluates `<text>` like any other argument, then evaluates what it gives from the viewpoint of `<object>`, under the same rules as `objeval()`: you must control `<object>` (or, when side-effect functions are off, have the see_all power), or the text evaluates with your privileges. Use it on text that holds code, such as a register or attribute filled with what a player typed, where `objeval()` would only substitute the register and give the code back unevaluated.

```sharp
&DATA`TEXT me=[add(1,2)] for %n
think objeval(me,v(DATA`TEXT))
think objevals(me,v(DATA`TEXT))
```

  Output: `[add(1,2)] for %n` from `objeval()`, then `3 for` and your name from `objevals()`.

::: seealso
- [OBJEVAL()]
- [S()]
:::
# objid()
<!-- since: 0.9.0 -->
`objid(<object>)`

  This function returns the object id of `<object>`, a value which uniquely identifies it for the life of the MUSH. The object id is the object's dbref, a colon character, and the object's creation time, in milliseconds since the epoch, equivalent to `[num(<object>)]:[csecs(<object>,ms)]` (PennMUSH stores seconds, so its objids end in `[csecs(<object>)]` instead; see help COMPATIBILITY IDENTITY)

  The object id can be used nearly anywhere the dbref can, and ensures that if an object's dbref is recycled, the new object won't be mistaken for the old object.

  The substitution %: returns the object id of the enactor.


::: seealso
- [NUM()]
- [CTIME()]
- [%#]
- [OBJIDS]
:::
# objmem()
<!-- since: 0.9.0 -->
`objmem(<object>)`

  Returns how many bytes `<object>` holds: its name, each attribute's name and value (colour counts as the ANSI codes that draw it), and each lock's name and key, counted as UTF-8. The box below holds its name (3 bytes), then NOTE (4) and its value (13). You must be able to examine `<object>`; otherwise it returns `#-1 PERMISSION DENIED: CANNOT EXAMINE`.

```sharp
> @create Box
> think objmem(Box)
3
> &NOTE Box=Hello, world.
> think objmem(Box)
20
```

::: seealso
- [PLAYERMEM()]
- [SIZE()]
- [PLAYMEM()]
:::
# oemit()
# nsoemit()
<!-- since: 0.9.0 -->
`oemit([<room>/]<object> [... <object>], <message>)`<br>
`nsoemit([<room>/]<object> [... <object>], <message>)`

  Sends `<message>` to all objects in `<room>` (default is the location of `<object>`(s)) except `<object>`(s), as per @oemit.

  nsoemit() works like @nsoemit.

# open()
<!-- since: 0.9.0 -->
`open(<exit name>[, <destination>[, <source>[, <dbref>]]])`

  This function attempts to open an exit named `<exit name>`. The exit will be opened in the room `<source>`, if given, or the caller's current location if no `<source>` is specified.

  If a `<destination>` is given, it will attempt to link the exit to `<destination>` after opening it.

  Wizards and objects with the PICK_DBREFS power can specify an unused dbref for the new exit.

  It returns the dbref of the newly created exit, or #-1 on error.


::: seealso
- [@open]
- [@link]
- [DIG()]
- [LINK()]
- [CREATE()]
- [PCREATE()]
- [CLONE()]
:::
# or()
# cor()
<!-- since: 0.9.0 -->
`or(<boolean1>[, <boolean2>, ... , <booleanN>])`<br>
`cor(<boolean1>[, <boolean2>, ... , <booleanN>])`

  These functions take a number of boolean values, and return 1 if any of them are true, and 0 if all are false. or() always evaluates all of its arguments, while cor() stops evaluating as soon as one is true.

  Prefer cor(): it skips work the answer no longer needs. Use or() only when every argument has a side effect that must run.

  As in TinyMUX, a single argument is tested on its own: `or(0)` is 0. With the `mux_logic` @config option on, each argument is tested by its leading signed integer, as TinyMUX and RhostMUSH do, so `or(0,abc)` is 0. See [compatibility config].


::: seealso
- [boolean values]
- [AND()]
- [NOR()]
- [FIRSTOF()]
- [ALLOF()]
- [LMATH()]
- [ANDBOOL()]
:::
# orflags()
# orlflags()
<!-- since: 0.9.0 -->
`orflags(<object>, <string of flag characters>)`<br>
`orlflags(<object>, <list of flag names>)`

  These functions return 1 if `<object>` has any of the given flags, and 0 if it does not. orflags() takes a string of single flag letters, while orlflags() takes a space-separated list of flag names. In both cases, a ! before the flag means "not flag".

  If there is a syntax error like a ! without a following flag, '#-1 INVALID FLAG' is returned. Unknown flags are treated as being not set.

  Examples: Check to see if %# is set Wizard, Dark, or not set Ansi.<br>
    > say orflags(%#, WD!A)<br>
    > say orlflags(%#, wizard dark !ansi)


::: seealso
- [ANDFLAGS()]
- [FLAGS()]
- [LFLAGS()]
- [ORLPOWERS()]
:::
# orlpowers()
<!-- since: 0.9.0 -->
`orlpowers(<object>, <list of powers>)`

  This function returns 1 if `<object>` has at least one of the powers in a specified list, and 0 if it does not. The list is a space-separated list of power names. A '!' preceding a flag name means "not power".

  Thus, ORLPOWERS(me, poll login) would return 1 if I have the poll and login powers. ORLFLAGS(me, functions !guest) would return 1 if I have the functions power or are not a guest.

  If there is a syntax error like a ! without a following power, '#-1 INVALID POWER' is returned. Unknown powers are treated as being not set.


::: seealso
- [POWERS()]
- [ANDLPOWERS()]
- [@power]
- [ORFLAGS()]
- [ORLFLAGS()]
:::
# owner()
<!-- since: 0.9.0 -->
`owner(<object>[/<attribute>][, <new owner>[, preserve]])`

  Given just an object, it returns the owner of the object. Given an object/attribute pair, it returns the owner of that attribute, or #-1 if the attribute is missing or you cannot read it.

  Given a `<new owner>`, owner() changes the owner as @chown does, or as @atrchown does for an object/attribute pair, and returns 1 if it changed and 0 if it did not. `preserve` is @chown/preserve. Changing ownership needs function side effects and permission to use @chown.


::: seealso
- [LOCKOWNER()]
- [@chown]
- [@atrchown]
- [@attrchown]
- [ATTRIB-OWNERSHIP]
:::

# pack()
<!-- since: 0.9.0 -->
`pack(<number>[, <radix>[, <baseconv digits>]])`

  Writes the integer `<number>` in base `<radix>`, which is 2 to 64 and defaults to 64. unpack() reads it back. The digits are:

  "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz@$"

  Every one of them can appear in an attribute name, so a radix-64 number makes a short attribute name. A negative number is written with a leading `-`. With `<baseconv digits>`, radix 63 and 64 have no digit to spare for it, so a negative number is an error there.

  When `<baseconv digits>` is true, the digits are baseconv()'s instead: lower case up to radix 36, and its base64 url string above that. pack(<number>,<radix>,1) is baseconv(<number>,10,<radix>).

  pack() and unpack() come from TinyMUX and RhostMUSH.

  Examples:
```sharp
think pack(255,16)
FF
think pack(255)
3$
think pack(255,16,1)
ff
think pack(-10,2)
-1010
think pack(-629126998)
-bVxTM
```


::: seealso
- [UNPACK()]
- [BASECONV()]
:::

# parent()
<!-- since: 0.9.0 -->
`parent(<object>[, <new parent>])`

  This function returns the dbref number of an object's parent. You must be able to examine the object to do this. If you specify a second argument, parent() attempts to change the parent first. You must control `<object>`, and be allowed to @parent to `<new parent>`.


::: seealso
- [@parent]
- [ANCESTORS]
- [pfun()]
- [LPARENT()]
- [PARENTS()]
:::
# pemit()
# nspemit()
# prompt()
# nsprompt()
<!-- since: 0.9.0 -->
`pemit(<object list|port numbers>, <message>)`<br>
`nspemit(<object list|port numbers>, <message>)`<br>
`prompt(<object list>, <message>)`<br>
`nsprompt(<object list>, <message>)`

  With an `<object list>`, pemit() will send each object on the list a message, as per the @pemit/list command. It returns nothing. It respects page-locks and HAVEN flags on players. With `<port numbers>`, pemit() sends the message to the specified ports only, like @pemit/port/list.

  nspemit() works like @nspemit/list.

  prompt() adds a telnet GOAHEAD to the end of the message, as per the @prompt command. nsprompt() that works like @nsprompt.


::: seealso
- [@prompt]
- [@nspemit]
- [PROMPT_NEWLINES]
:::
# permission()
<!-- since: 0.9.0 -->
`permission(<object>, <permission>)`

  Returns 1 if `<object>` holds `<permission>`, and 0 if not. The answer is the same one the game and the web portal use when that object tries the action, so softcode can check ahead of time instead of keeping its own list of staff. `<permission>` may be built in or one the game defined with `@permission/define`, such as `scene.close`. Any other name returns `#-1 NO SUCH PERMISSION`; @permission lists them all.

  You may ask only about an object whose roles you may see: yourself, and what you control. Staff may ask about anyone, and an object may ask about whoever its owner may. Otherwise the answer is `#-1 PERMISSION DENIED`. See [roles seeing].

  Example:
```sharp
think permission(me, wiki.delete)
0
```


::: seealso
- [HASROLE()]
- [roles]
- [@role]
- [@permission]
- [HASDEPOWER()]
- [ROLES()]
:::
# pi()
<!-- since: 0.9.0 -->
`pi()`

  Returns the value of "pi" (3.14159265358979323846264338327, rounded to the game's float_precision setting).
# pidinfo()
<!-- since: 0.9.0 -->
`pidinfo(<pid>[, <list of fields>[, <output separator>]])`

  This function returns information about a process id if the player has permission to see the process. The `<list of fields>` is a space-separated list that may contain the following elements:

    queue       the queue ("wait" or "semaphore") for the process<br>
    executor    the queueing object (also "player")<br>
    time        remaining time for timed queued entries (or -1)<br>
    object      the semaphore object for semaphores (or #-1)<br>
    attribute   the semaphore attribute for semaphores (or #-1)<br>
    command     the queued command

  A field may be shortened to any prefix of its name, and an unknown one is left out. If `<list of fields>` is not provided, all fields are returned. The fields are separated by `<output separator>`, which defaults to a space. A pid that is not queued returns #-1 INVALID PID.

```sharp
@wait me/SEMAPHORE=think Done
think pidinfo(lpids(me,semaphore),queue object command,|)
```
  Output: `semaphore|<your dbref>|think Done`.


::: seealso
- [@ps]
- [LPIDS()]
- [GETPIDS()]
- [PID()]
:::
# playermem()
<!-- since: 0.9.0 -->
`playermem(<player>)`

  Returns how many bytes everything `<player>` owns holds, the player included, counted as [objmem()] counts one object. You must be able to examine `<player>`; otherwise it returns `#-1 PERMISSION DENIED: CANNOT EXAMINE`. A name that is not a player's returns `#-1 NO MATCH`.

```sharp
> think [objmem(me)] [objmem(Box)] [playermem(me)]
99 20 119
```

::: seealso
- [OBJMEM()]
- [PLAYMEM()]
- [SIZE()]
:::
# player()
<!-- since: 0.9.0 -->
`player(<port>)`

  Returns the dbref of the player connected to a given port. Mortals can only use this function on their own ports, while See_All players can use it on any port.


::: seealso
- [LPORTS()]
:::
# pmatch()
<!-- since: 0.9.0 -->
`pmatch(<name>)`

  pmatch() attempts to find a player called `<name>`, which should be the full or partial name of a player (possibly prefixed with a "*") or a dbref. First, it checks to see if `<name>` is the dbref, full name, or alias of a player; if so, their dbref is returned. Otherwise, it checks for partial matches against the names of online players. If there are no matches, #-1 is returned. If there are multiple matches, pmatch() returns #-2. Otherwise, the matching player's dbref is returned.

  pmatch() does not check for the string "me". If you wish to do that, you should use locate (for example, locate(`<player>`, `<name>`, PFym)).


::: seealso
- [NUM()]
- [NAMELIST()]
- [locate()]
- [PFIND()]
:::
# motd()
# wizmotd()
# downmotd()
# fullmotd()
<!-- since: 0.9.0 -->
`motd()`<br>
`wizmotd()`<br>
`downmotd()`<br>
`fullmotd()`

  These functions return the Message of the Day that [@motd] set, one function per `<type>`: motd() the connect MotD, wizmotd() the wizard one, downmotd() the one shown when logins are disabled, and fullmotd() the one shown when every connection is in use. A MotD that has not been set returns the empty string.

  motd() is readable by anyone, since every player sees the connect MotD on the way in. The other three are Wizard-only and return `#-1 PERMISSION DENIED` to anyone else, matching who [@motd/list] shows them to.

  These are SharpMUSH functions; PennMUSH exposes the same text only through [@motd].


::: seealso
- [@motd]
- [POLL()]
- [@poll]
:::
# poll()
<!-- since: 0.9.0 -->
`poll()`

  This function returns the current @poll.


::: seealso
- [@poll]
- [DOING()]
- [@doing]
- [FULLMOTD()]
:::
# lpids()
<!-- since: 0.9.0 -->
`lpids([<object>[, <queue types>]])`

  This function returns a list of queue process ids (pids). Only commands queued by objects with the same owner as `<object>` are listed. If you are a Wizard or Royalty or have the See_Queue power, you can specify "all" for `<object>` to get pids for everyone's queue entries. `<object>` defaults to the caller, or "all" for those privileged callers. Otherwise you must own or control `<object>`.

  `<queue types>` should be a list of one or more of the following words, to filter the pids returned:<br>
    wait        --  Only return wait queues<br>
    semaphore   --  Only return semaphore queues<br>
    independent --  Only return commands queued by `<object>` specifically, instead of all objects with the same owner as `<object>`.<br>
  If not specified, it defaults to "wait semaphore". Wait queue pids come first, soonest first, then semaphore pids. Any other word returns #-1 INVALID ARGUMENT.


::: seealso
- [@ps]
- [GETPIDS()]
- [PIDINFO()]
- [PID()]
:::
# lports()
# ports()
<!-- since: 0.9.0 -->
`lports([<viewer>[, <status>]])`<br>
`ports(<player name>)`

  These functions return the list of descriptors ("ports") that are used by connected players. lports() returns all ports, in the same order as lwho() returns dbrefs, and ports() returns those a specific player is connected to, from most recent to least recent. Mortals can use ports() on themselves, but only See_All players can use ports() on others, or use lports().

  If lports() is given a `<viewer>`, only the ports of connections which `<viewer>` can see are returned, in the same way as lwho(`<viewer>`) works.

  The `<status>` argument for lports() controls whether or not ports which are not connected to (ie, at the login screen) are included, and must be one of "all", "online" or "offline".

  These port numbers also appear in the wizard WHO, and can be used with @boot/port, page/port, and the functions that return information about a connection to make them use a specific connection rather than the least-idle one when a player has multiple connections open. Players can get information about their own connections. See_all is needed to use them to get information about other people's ports.


::: seealso
- [LWHO()]
- [PLAYER()]
- [Connection functions]
- [LOOKUP_SITE()]
:::
# pos()
<!-- since: 0.9.0 -->
`pos(<needle>, <haystack>)`

  This function returns the position that `<needle>` begins in `<haystack>`. Unlike most other string functions, the first character of `<haystack>` is numbered 1, not 0. If `<needle>` is not present in `<haystack>`, pos() returns #-1.


::: seealso
- [MEMBER()]
- [element()]
- [LPOS()]
- [WORDPOS()]
:::
# poss()
# %p
<!-- since: 0.9.0 -->
`poss(<object>)`

  Returns the possessive pronoun - his/her/its - for an object. The %p substitution also returns the possessive pronoun of the enactor.


::: seealso
- [SUBJ()]
- [OBJ()]
- [APOSS()]
:::
# power()
<!-- since: 0.9.0 -->
`power(<number>, <exponent>)`

  Returns `<number>` to the power of `<exponent>`.

  (For the functional version of @power, see [POWERS()].)


::: seealso
- [ROOT()]
- [EXP()]
:::
# powers()
<!-- since: 0.9.0 -->
`powers()`<br>
`powers(<object>)`<br>
`powers(<object>, <power>)`

  With no arguments, powers() returns a space-separated list of all defined @powers on the MUSH. With one argument, it returns a list of the powers possessed by `<object>`.

  With two arguments, it attempts to set `<power>` on `<object>`, as per @power `<object>`=`<power>`.


::: seealso
- [ANDLPOWERS()]
- [ORLPOWERS()]
- [@power]
:::
# quota()
<!-- since: 0.9.0 -->
`quota(<player>)`

  Returns the player's quota, the maximum number of objects they can create if quotas are in effect. Returns 99999 for players with the No_Quota @power, so it's safe to use in numerical comparisons.

  You must control `<player>` or have the See_All or Quotas @powers to use this function.


::: seealso
- [@quota]
- [@quota administrative quota changes]
- [QUOTAS]
- [@power]
- [HASQUOTA()]
:::
# r()
# %q
# r-function
<!-- since: 0.9.0 -->
`r(<register>[, <type>])`

  The r() function can be used to access registers. It can retrieve the value of q-registers set with setq() and related functions, as well as the 30 stack values (the first ten of which are also available via %0-%9), and also iter() and switch() context (also available through itext() and stext(), respectively). The registers() function can be used to obtain a list of available registers.

  `<type>` defaults to "qregisters", and must be one of:

    qregisters - registers set with setq(), setr() and similar functions<br>
    args       - the stack, usually accessed via %0-%9. There are up to 30 stack registers, plus named arguments from regexp $-commands, mapsql() and uargs(), also available as `%<name>`. Names are case-insensitive.<br>
    iter       - itext() context from iter() or @dolist. Must be an int, or "L" for the outermost itext().<br>
    switch     - stext() context from switch() or @switch. Must be an int, or "L" for the outermost stext()<br>
    regexp     - regexp capture names from re*() regexp functions

  qregisters can also be accessed via the %qX (for one-char register names) or `%q<X>` (for registers with longer names) substitutions.


::: seealso
- [setq()]
- [LETQ()]
- [LISTQ()]
- [REGISTERS()]
- [V()]
- [ilev()]
- [STEXT()]
:::
# rand()
<!-- since: 0.9.0 -->
`rand()`<br>
`rand(<num>)`<br>
`rand(<min>, <max>)`

  Return a random number.

  The first form returns a floating-point number in the range 0 <= n < 1.

  The second form returns an integer between 0 and `<num>`-1, inclusive (or between 0 and `<num>`+1, for negative `<num>`s).

  The third returns an integer between `<min>` and `<max>`, inclusive.

  If called with an invalid argument, rand() returns an error message<br>
  beginning with #-1.


::: seealso
- [RANDWORD()]
- [LRAND()]
- [PICKRAND()]
- [RANDEXTRACT()]
:::
# randword()
# pickrand()
<!-- since: 0.9.0 -->
`randword(<list>[, <delimiter>])`

  Returns a randomly selected element from `<list>`. Elements of the list are separated by `<delimiter>`, which defaults to a space.

  pickrand() is an alias for randword().


::: seealso
- [RAND()]
- [RANDEXTRACT()]
- [CHOOSE()]
:::
# randextract()
<!-- since: 0.9.0 -->
`randextract(<list>[, <count>[, <delim>[, <type>[, <osep>]]]])`

  Returns up to `<count>` random elements from the `<delim>`-separated `<list>`. The following `<type>`s are available:<br>
    R - Grab `<count>` elements from `<list>` at random, but don't duplicate any elements<br>
    L - Grab `<count>` elements from `<list>`, in order, starting at a random element<br>
    D - Grab `<count>` elements from `<list>` at random, with duplicates allowed

  randextract() may return less than `<count>` elements for `<type>`s L and R, depending on the random element chosen and the length of `<list>`. Elements of the returned list are separated by `<osep>`, which defaults to `<delim>`. `<delim>` defaults to a single space, `<count>` defaults to 1, and `<type>` defaults to R.

  Examples:
```sharp
say randextract(this is a test,3)
You say, "this test a"
say randextract(this@is@a@test,3,@)
You say, "this@a@test"
say randextract(this is a test,3,,L,*)
You say, "this*is*a"
say randextract(this is a test,6,,D)
You say, "this test is this is is"
```


::: seealso
- [RAND()]
- [RANDWORD()]
- [PICKRAND()]
:::
# regedit()
# regeditall()
# regediti()
# regeditalli()
<!-- since: 0.9.0 -->
`regedit(<string>, <regexp>, <replace>[, ... , <regexpN>, <replaceN>])`<br>
`regediti(<string>, <regexp>, <replace>[, ... , <regexpN>, <replaceN>])`<br>
`regeditall(<string>, <regexp>, <replace>[, ... , <regexpN>, <replaceN>])`<br>
`regeditalli(<string>, <regexp>, <replace>[, ... , <regexpN>, <replaceN>])`

  These functions edit `<string>`, replacing the part of the string which matches the regular expression `<regexp>` with the accompanying `<replace>`. In `<replace>`, the string "$`<number>`" is expanded during evaluation to the `<number>`th sub-expression, with $0 being the entire matched section. If you use named sub-expressions `(?<name>subexpr)`, they are referred to with "$`<name>`". Note that, with named sub-expressions, the "<>" are literal.

  regedit() only replaces the first match, while regeditall() replaces all matches. The versions ending in i are case insensitive. The `<replace>` argument is evaluated once for each match, allowing for more complex transformations than is possible with straight replacement.

  Escape grouping parentheses for the default MUSH argument parser with `%(`/`%)`, as shown below. See [regexp syntax] for other escaping rules.

  Examples:
```sharp
say regedit(this test is the best string, %(?<char>.%)est, $<char>rash)
You say, "this trash is the best string"
say regeditall(this test is the best string, %(.%)est, capstr($1)rash)
You say, "this Trash is the Brash string"
```


::: seealso
- [EDIT()]
- [@edit]
- [regmatch()]
- [GRAB()]
:::
# regreplace()
<!-- since: 0.9.0 -->
`regreplace(<string>, <regexp>, <replacement>[, <flags>])`

  Replaces every part of `<string>` that matches `<regexp>` with `<replacement>`, and returns the result. `<replacement>` may refer to captured groups with `$1`, `$2` and so on, or by name with `${name}`.

  `<flags>` is a string of letters; only `i` (match case-insensitively) is meaningful. Replacement is always global, so a `g` is accepted and changes nothing. An invalid `<regexp>` returns `#-1 INVALID REGEX`.

  Its replacement tokens and numeric group order are those of .NET, unlike `regedit()` softcode captures. Use `lit()` when the replacement contains literal braces, for example `lit(${name})`.

  This is a SharpMUSH function. PennMUSH spells the same idea [REGEDIT()], which takes alternating pattern/replacement pairs instead of a flags argument and uses `$1` / `$<name>` softcode capture substitutions.


::: seealso
- [REGEDIT()]
- [regmatch()]
- [regexp syntax]
:::
# remit()
# nsremit()
<!-- since: 0.9.0 -->
`remit(<object list>, <message>)`<br>
`nsremit(<object list>, <message>)`

  Sends a message to the contents of all the objects specified in `<object list>`, as per @remit/list.

  nsremit() works like @nsremit/list.


::: seealso
- [@remit]
- [PEMIT()]
- [NSLEMIT()]
:::
# remove()
<!-- since: 0.9.0 -->
`remove(<list>, <words>[, <delimiter>[, <osep>]])`

  This function removes the first occurrence of every word in the list `<words>` from `<list>`, and returns the resulting `<list>`. It is case sensitive.

  Elements of `<list>` and `<words>` are both separated by `<delimiter>`, which defaults to a space. `<osep>`, as in TinyMUX, separates the elements of the result; it defaults to `<delimiter>`.

  Examples:
```sharp
think remove(this is a test, is)
this a test
think remove(a|b|c, b, |, -)
a-c
```


::: seealso
- [INSERT()]
- [LDELETE()]
- [SETDIFF()]
- [DELEXTRACT()]
:::
# render()
<!-- since: 0.9.0 -->
`render(<string>, <formats>)`

  This function renders the given `<string>` into a given format. Most useful when coding bots, or inserting text into an SQL database to display on a website. `<formats>` is a space-separated list of one or more of the following:

    ansi      --  Convert colors to raw ANSI tags (requires Can_Spoof power)<br>
    html      --  Escape HTML entities (< to &lt;, etc) and convert Pueblo to HTML tags<br>
    markdown  --  Write the string as Markdown, with highlighting as bold and a table as a pipe table<br>
    noaccents --  Downgrade accented characters, as per stripaccents()<br>
    markup    --  Accepted for compatibility; it has no effect

  Examples:
```sharp
say render(<Test 1> & [tagwrap(u,Test 2)], html)
You say, "&lt;Test 1&gt; &amp; <u>Test 2</u>"
```


::: seealso
- [STRIPACCENTS()]
- [STRIPANSI()]
- [pueblo]
- [@sql]
- [TAGWRAP()]
- [json()]
- [DECOMPOSEWEB()]
:::
# repeat()
<!-- since: 0.9.0 -->
`repeat(<string>, <number>)`

  This function simply repeats `<string>`, `<number>` times. No spaces are inserted between each repetition.

  Example:
```sharp
say repeat(Test, 5)
You say, "TestTestTestTestTest"
```


::: seealso
- [SPACE()]
:::
# lreplace()
# replace()
<!-- since: 0.9.0 -->
`lreplace(<list>, <position(s)>, <new item>[, <delimiter>[, <osep>]])`

  This replaces the item(s) at the given `<position(s)>` in `<list>` with `<new item>`. `<delimiter>` defaults to a space, and `<osep>` defaults to `<delimiter>`. Null items are counted when determining position.

  If `<position>` is negative, it counts backwards from the end of the list. A `<position>` of -1 will replace the last element, -2 the element before last, and so on.

  Examples:
```sharp
say lreplace(Turn north at the junction,2,south)
You say, "Turn south at the junction"
```

    > say lreplace(Turn north at the junction,-1,crossroads)<br>
    You say, "Turn north at the crossroads"

    > say lreplace(blue|red|green|yellow,3,white,|)<br>
    You say, "blue|red|white|yellow"

    > say lreplace(this starts and ends the same, 1 -1, foo)<br>
    You say, "foo starts and ends the foo"

  replace() is an alias for lreplace(), for backwards compatability.


::: seealso
- [LDELETE()]
- [INSERT()]
- [SETDIFF()]
- [SPLICE()]
- [STRREPLACE()]
- [AINDEX()]
- [creplace()]
:::
# lrooms()
<!-- since: 0.9.0 -->
`lrooms(<room>[, <depth>[, <all>[, <objid>]]])`

  Returns the rooms you can reach from `<room>` through exits you can see, up to `<depth>` steps away. `<depth>` defaults to 1 and can be at most 50. Exits on the room's parents count too. With the `rhost_lrooms` @config option on, as on RhostMUSH, any depth is taken: 0 follows exits as far as they lead, a negative depth counts as 1, and at most 1,000 rooms are listed. See [compatibility config].

  If `<all>` is false, only the rooms exactly `<depth>` steps away are listed; by default every room on the way is listed. A room is listed only if you can examine it, are in it, or it is the enactor. `<room>` itself is never listed. The result is in dbref order, as objids when `<objid>` is true.

  Example:
```sharp
@dig/teleport Hub=North;n,South;s
@dig North Room=North;n,South;s
think lrooms(here)
#123
```

::: seealso
- [LEXITS()]
- [EXITMAP()]
:::
# rest()
<!-- since: 0.9.0 -->
`rest(<list>[, <delimiter>])`

  Returns a list minus its first element.


::: seealso
- [AFTER()]
- [FIRST()]
- [LAST()]
- [BUTLAST()]
:::
# revwords()
<!-- since: 0.9.0 -->
`revwords(<list>[, <delimiter>[, <output separator>]])`

  This function reverses the order of words in a list. List elements are separated by `<delimiter>`, which defaults to a space. Elements in the reversed list are separated by `<ouput separator>`, which defaults to the delimiter.

  Example:
```sharp
say revwords(foo bar baz eep)
You say, "eep baz bar foo"
```


::: seealso
- [FLIP()]
- [REVERSE()]
:::
# right()
<!-- since: 0.9.0 -->
`right(<string>, <length>)`

  Returns the `<length>` rightmost characters from `<string>`.


::: seealso
- [LEFT()]
- [MID()]
- [RJUST()]
:::
# rjust()
<!-- since: 0.9.0 -->
`rjust(<string>, <length>[, <fill>[, <truncate?>]])`

  This function returns `<string>`, padded on the left with the string `<fill>` until it's `<length>` characters long. `<fill>` can be more than one character in length, and defaults to a single space.

  If `<string>` is longer than `<length>`, it will be returned unaltered, unless `<truncate?>` is true, in which case only the last `<length>` characters of `<string>` are returned.

  Examples:
```sharp
say -[rjust(foo,6)]-
You say, "-   foo-"
```

    > say %r0[rjust(foo,6,-)]%r01234567<br>
    You say, "<br>
    0---foo7<br>
    01234567"

    > say rjust(foo,12,=-)<br>
    You say, "=-=-=-=-=foo"

    > say rjust(This is too long,9,,1)<br>
    You say, " too long"


::: seealso
- [align()]
- [CENTER()]
- [LJUST()]
- [RIGHT()]
- [RPAD()]
:::
# rloc()
<!-- since: 0.9.0 -->
`rloc(<object>, <levels>)`

  This function may be used to the get the location of `<object>`'s location (and on through the levels of locations), substituting for repeated nested loc() calls. `<levels>` indicates the number of loc()-equivalent calls to make; i.e., loc(loc(`<object>`)) is equivalent to rloc(`<object>`,2). rloc(`<object>`,0) is equivalent to num(`<object>`), and rloc(`<object>`,1) is equivalent to loc(`<object>`).

  If rloc() encounters a room, the dbref of that room is returned. If rloc() encounters an exit, the dbref of that exit's source room is returned. You must control `<object>`, be near it, or it must be a findable player.


::: seealso
- [LOC()]
- [WHERE()]
- [ROOM()]
- [RNUM()]
- [locate()]
:::
# rnum()
<!-- since: 0.9.0 -->
`rnum(<container>, <object>)`

  This function looks for an object called `<object>` located inside `<container>`. If a single matching object is found, its dbref is returned. If several matching objects are found, #-2 is returned, and if nothing matches, or you lack permission, #-1 is returned.

  You must be able to examine `<container>` to use this function.

  This function is deprecated; locate(`<container>`, `<object>`, i) should be used instead.


::: seealso
- [locate()]
- [NUM()]
- [RLOC()]
- [ROOM()]
- [LOC()]
- [WHERE()]
:::
# roles()
<!-- since: 0.9.0 -->
`roles(<object>[, <category>])`

  Returns the short names of the roles `<object>` holds, its own and its account's, highest priority first, with `everyone` last. With `<category>`, only the roles in that category.

  You may ask only about an object whose roles you may see: yourself, and what you control. Staff may ask about anyone, and an object may ask about whoever its owner may. Otherwise the answer is `#-1 PERMISSION DENIED`. See [roles seeing].

  A player holding `game.hide.roles` hides its roles from staff ranked below it, and they get only `everyone`; hasrole() still answers them. See [roles hidden].

  Example:
```sharp
think roles(*Ariel)
moderator player everyone
think roles(*Ariel,Staff)
moderator
```


::: seealso
- [HASROLE()]
- [PERMISSION()]
- [@role]
- [BITTYPE()]
- [roles]
:::
# roman()
<!-- since: 0.9.0 -->
`roman(<number>)`

  Writes `<number>`, a whole number from 1 to 3999999, in Roman numerals. Thousands from 4000 up, which take a bar over the letter on paper, are written in lower case: v is 5000, x 10000, l 50000, c 100000, d 500000 and m 1000000.

  Examples:
```sharp
think roman(1999)
MCMXCIX
think roman(4)
IV
think roman(777777)
dcclxxvMMDCCLXXVII
```
# room()
<!-- since: 0.9.0 -->
`room(<object>)`

  Returns the "absolute" location of an object. This is always a room; it is the container of all other containers of the object. The "absolute" location of an object is the place @lemit messages are sent to and NO_TEL status determined. You must control the object, be See_All, or be near the object in order for this function to work. The exception to this are players; if `<object>` is a player, the ROOM() function may be used to find the player's absolute location if the player is not set UNFINDABLE.


::: seealso
- [LOC()]
- [RLOC()]
- [RNUM()]
- [WHERE()]
- [locate()]
:::
# root()
<!-- since: 0.9.0 -->
`root(<number>, <n>)`

  Returns the n-th root of `<number>`. The 2nd root is the square root, the 3rd the cube root, and so on.

  Examples:
```sharp
think root(27, 3)
3
think power(3, 3)
27
```


::: seealso
- [SQRT()]
- [POWER()]
:::
# round()
# ceil()
# floor()
<!-- since: 0.9.0 -->
`round(<number>, <places>[, <pad>])`<br>
`floor(<number>)`<br>
`ceil(<number>)`

  round() rounds `<number>` to `<places>` decimal places. `<places>` must be between 0 and config(float_precision). If the optional `<pad>` argument is true, the result will be padded with 0s if it would otherwise have fewer than `<places>` digits after the decimal point.

  floor() rounds `<number>` down, and ceil() rounds `<number>` up, to 0 decimal places.

  Examples:
```sharp
think round(3.14159, 2)
3.14
think round(3.5, 3, 1)
3.500
think ceil(3.14159)
4
think floor(3.14159)
3
```


::: seealso
- [BOUND()]
- [TRUNC()]
:::
# rpad()
<!-- since: 0.9.0 -->
`rpad(<string>, <width>[, <fill>])`

  Puts `<string>` at the right of a field `<width>` characters wide, as TinyMUX's rpad() does. The `<fill>` pattern, a space by default, repeats from the first character of the field. A `<string>` wider than the field is returned whole, whatever `mux_justify` says.

  Examples:
```sharp
think -[rpad(foo,6)]-
-   foo-
think =[rpad(bar,5,.)]=
=..bar=
```

::: seealso
- [RJUST()]
- [LPAD()]
- [CPAD()]
:::
# s()
# s-function
<!-- since: 0.9.0 -->
`s(<string>)`

  This function performs a second round of evaluation on `<string>`, and returns the result. It should be considered extremely dangerous to use on user input, or any other string which you don't have complete control over. There are very few genuine uses for this function; things can normally be achieved another, safer way.

  Example:
```sharp
&test me=$eval *: say When we eval %0, we get [s(%0)]
eval \[ucstr(test)]
You say, "When we eval [ucstr(test)], we get TEST"
```


::: seealso
- [OBJEVAL()]
- [DECOMPOSE()]
:::
# scan()
<!-- since: 0.9.0 -->
`scan(<looker>, <command>[, <switches>])`<br>
`scan(<command>)`

  This function works like @scan, and returns a space-separated list of dbref/attribute pairs containing $-commands that would be triggered if `<command>` were run by `<looker>`. You must control `<looker>` or be See_All to use this function. Only objects you can examine are included in the output.

  If no `<looker>` is specified, it defaults to the executor.

  `<switches>` is a space-separated list of strings to limit which objects are checked for $-commands. Valid switches are:<br>
    room      --  check `<looker>`'s location and its contents<br>
    me        --  check `<looker>`<br>
    inventory --  check objects in `<looker>`'s inventory<br>
    self      --  check `<looker>` and objects in `<looker>`'s inventory<br>
    zone      --  check `<looker>`'s location's zone, and `<looker>`'s own zone<br>
    globals   --  check objects in the Master Room<br>
    all       --  all of the above (the default)<br>
    break     --  once a match is found, don't check in other locations

  The order of searching for the "break" switch is the same as the order for normal $-command matching, as described in [evaluation order].


::: seealso
- [@scan]
- [@sweep]
- [MASTER ROOM]
- [evaluation order]
- [$-commands]
:::
# scramble()
<!-- since: 0.9.0 -->
`scramble(<string>)`

  This function scrambles a string, returning a random permutation of its characters. Note that this function does not pay any attention to spaces or other special characters; it will scramble these characters just like normal characters.

  Example:
```sharp
say scramble(abcdef)
You say, "cfaedb"
```


::: seealso
- [SHUFFLE()]
:::
# secs()
<!-- since: 0.9.0 -->
`secs([<precision>])`<br>
`secs(<zone>[, <digits>])`

  This function returns the number of elapsed seconds since midnight, January 1, 1970 UTC. UTC is the base time zone, formerly GMT. This is a good way of synchronizing things that must run at a certain time.

  The second form is TinyMUX's. `<zone>` is `utc`, the same count, or `local`, which adds the server's offset from UTC so that convsecs(..., utc) shows the server's local time. `<digits>`, 0 to 7, is how many decimal places to show; the clock is read to the millisecond, so places past the third are 0. Without `<digits>` the count is in whole seconds.

  Examples:
```sharp
think secs()
1761609600
think secs(utc, 3)
1761609600.125
```


::: seealso
- [CONVSECS()]
- [time()]
- [CSECS()]
- [MSECS()]
:::
# secure()
<!-- since: 0.9.0 -->
`secure(<string>)`

  This function returns `<string>` with all "dangerous" characters replaced by spaces. Dangerous characters are<br>
    ( ) [ ] { } $ % , ^ ;<br>
  Note that the use of this function is very rarely needed.

  Marked list separators in `<string>` lose their mark, as with unmark(): see [list separators].


::: seealso
- [DECOMPOSE()]
- [ESCAPE()]
- [UNMARK()]
- [escapex()]
- [SECUREX()]
:::
# set()
<!-- since: 0.9.0 -->
`set(<object>[/<attribute pattern>], <flag>)`<br>
`set(<object>, <attribute>:<value>)`

  This function is equivalent to @set, and can be used to toggle flags and set attributes. The two arguments to the function are the same as the arguments that would appear on either side of the '=' in @set, so ``set(me/CMD`*,no_inherit)`` changes every matching attribute. This function returns nothing.

  The attribute-setting ability of set() is deprecated. You should use attrib_set() instead; it's easier to read, and allows you to clear attributes, too.


::: seealso
- [ATTRIB_SET()]
- [@set]
- [WIPE()]
:::
# setdiff()
<!-- since: 0.9.0 -->
`setdiff(<list1>, <list2>[, <delimiter>[, <sort type>[, <osep>]]])`

  This function returns the difference of two sets -- i.e., the elements in `<list1>` that aren't in `<list2>`. The list that is returned is sorted. Natural sorting is the default. You can change this with the fourth argument, which is a sort type as defined in [SORTING]. With four arguments, an empty fourth joins without separators. Otherwise it is a sort type; unknown types keep the default sort. Output uses the input delimiter unless you supply `<osep>` as argument five.

  Example:
```sharp
say setdiff(foo baz gleep bar, bar moof gleep)
You say, "baz foo"
```


::: seealso
- [SETINTER()]
- [SETSYMDIFF()]
- [SETUNION()]
:::
# setsymdiff()
<!-- since: 0.9.0 -->
`setsymdiff(<list1>, <list2>[, <delimiter>[, <sort type>[, <osep>]]])`

  This function returns the symmetric difference of two sets -- i.e., the elements that only appear in one or the other of the lists, but not in both. The list that is returned is sorted. Natural sorting is the default. You can change this with the fourth argument, which is a sort type as defined in [SORTING]. With four arguments, an empty fourth joins without separators. Otherwise it is a sort type; unknown types keep the default sort. Output uses the input delimiter unless you supply `<osep>` as argument five.

  Example:
```sharp
say setsymdiff(foo baz gleep bar, bar moof gleep)
You say, "baz foo moof"
```


::: seealso
- [SETDIFF()]
- [SETINTER()]
- [SETUNION()]
:::
# setinter()
<!-- since: 0.9.0 -->
`setinter(<list1>, <list2>[, <delimiter>[, <sort type>[, <osep>]]])`

  This function returns the intersection of two sets -- i.e., the elements that are in both `<list1>` and `<list2>`. The list that is returned is sorted. Natural sorting is the default. You can change this with the fourth argument, which is a sort type as defined in [SORTING]. With four arguments, an empty fourth joins without separators. Otherwise it is a sort type; unknown types keep the default sort. Output uses the input delimiter unless you supply `<osep>` as argument five.

  Example:
```sharp
say setinter(foo baz gleep bar, bar moof gleep)
You say, "bar gleep"
```


::: seealso
- [SETDIFF()]
- [SETSYMDIFF()]
- [SETUNION()]
- [LISTDIFF()]
- [SORTING]
:::
# listq()
# unsetq()
<!-- since: 0.9.0 -->
`listq([<pattern>])`<br>
`unsetq([<pattern1> [<pattern2> [...]]])`

  listq() returns a space-separated list of set q-registers with values available in the current q-register scope. If `<pattern>` is provided, then only those that match the wildcard pattern `<pattern>` will be returned.

  unsetq() without arguments clears all registers. Otherwise, unsetq() treats its arguments as lists of register name patterns, and will unset all those registers within the local scope. TinyMUX names one register an argument: `unsetq(a,b)` clears a and b.

  If unsetq() is inside of a letq(), and does not have an argument, it will clear the registers that letq() has protected. unsetq() with arguments clears the specified registers.

  unsetq(`<arg>`) will clear all registers returned by listq(`<arg>`).

  Example:
```sharp
think setq(name,Walker,num,#6061,loc,Bahamas)[listq()]
LOC NAME NUM
think setq(name,Walker,num,#6061,loc,Bahamas)[listq(n*)]
NAME NUM
think setq(name,Walker,num,#6061,loc,Bahamas)[unsetq(name)][listq()]
LOC NUM
think setq(name,Walker,num,#6061,loc,Bahamas)[unsetq(n*)][listq()]
LOC
```


::: seealso
- [setq()]
- [LETQ()]
- [R()]
- [LOCALIZE()]
- [REGISTERS()]
- [WILDCARDS]
- [setqm()]
:::
# registers()
<!-- since: 0.9.0 -->
`registers([<pattern>[, <types>[, <osep>]]])`

  The registers() function returns a list of the names of all existing registers of the specified `<types>`. `<types>` is a space-separated list containing zero or more of:

    qregisters - registers set with setq(), setr() and similar functions<br>
    args       - %0-%9 arguments<br>
    iter       - itext() context from iter() or @dolist<br>
    switch     - stext() context from switch() or @switch<br>
    regexp     - regexp capture names

  If `<types>` is empty, all types of registers are included. If `<pattern>` is specified, only registers whose name matches `<pattern>` will be included. The results are separated by `<osep>`, which defaults to a single space.

  The list returned may contain duplicates (for instance, if %0 and %q0 both have a value, the list will include "0" twice), and is not sorted in any particular order.


::: seealso
- [LISTQ()]
- [setq()]
- [LETQ()]
- [R()]
- [V()]
- [STEXT()]
- [ilev()]
- [registers]
:::
# setunion()
<!-- since: 0.9.0 -->
`setunion(<list1>, <list2>[, <delimiter>[, <sort type>[, <osep>]]])`

  This function returns the union of two sets -- i.e., all the elements of both `<list1>` and `<list2>`, minus any duplicate elements. The list returned is sorted. Natural sorting is the default. You can change this with the fourth argument, which is a sort type as defined in [SORTING]. With four arguments, an empty fourth joins without separators. Otherwise it is a sort type; unknown types keep the default sort. Output uses the input delimiter unless you supply `<osep>` as argument five.

  TinyMUX writes `<osep>` before `<sort type>`. A fourth argument that names no sort type, before a fifth that does, is read that way; under the `mux_arguments` @config option the fourth is always `<osep>` (`@@` for none). The same goes for setdiff(), setinter() and setsymdiff().

    > say setunion(B a c, b, %b, |, a)<br>
    You say, "B|a|b|c"

  Examples:
```sharp
say setunion(foo baz gleep bar, bar moof gleep)
You say, "bar baz foo gleep moof"
```

    > say setunion(1.1 1.0, 1.000)<br>
    You say, "1.0 1.000 1.1"

    > say setunion(1.1 1.0, 1.000, %b, f)<br>
    You say, "1.0 1.1"

  The sort type `keep` does not sort: each element stays where it first appears.


::: seealso
- [SETDIFF()]
- [SETINTER()]
- [SETSYMDIFF()]
- [LISTDIFF()]
- [SORTING]
- [UNIQUE()]
:::
# sha0()
<!-- since: 0.9.0 -->
`sha0(<string>)`

  Returns the SHA-0 cryptographic hash of the string. See RFC 3174 for more information. Deprecated; use digest() and higher strength algorithms instead. SharpMUSH does not provide SHA-0, so this always returns #-1 NOT SUPPORTED.


::: seealso
- [digest()]
:::
# shl()
<!-- since: 0.9.0 -->
`shl(<number>, <count>)`

  Performs a leftwards bit-shift on `<number>`, shifting it `<count>` times. This is equivalent to mul(`<number>`, power(2, `<count>`), but much faster.


::: seealso
- [SHR()]
:::
# shr()
<!-- since: 0.9.0 -->
`shr(<number>, <count>)`

  Performs a rightwards bit-shift on `<number>`, shifting it `<count>` times. This is equivalent to div(`<number>`, power(2, `<count>`), but much faster.


::: seealso
- [SHL()]
:::
# shuffle()
<!-- since: 0.9.0 -->
`shuffle(<list>[, <delimiter>[, <osep>]])`

  This function shuffles the order of the items of a list, returning a random permutation of its elements.

  `<delimiter>` defaults to a space, and `<osep>` defaults to `<delimiter>`.

  Example:
```sharp
say shuffle(foo bar baz gleep)
You say, "baz foo gleep bar"
```


::: seealso
- [SCRAMBLE()]
- [RANDWORD()]
- [RANDPOS()]
:::
# sign()
<!-- since: 0.9.0 -->
`sign(<number>)`

  Essentially returns the sign of a number -- 0 if the number is 0, 1 if the number is positive, and -1 if the number is negative. This is equivalent to bound(`<number>`, -1, 1).

  Example:
```sharp
say sign(-4)
You say, "-1"
```

    > say sign(2)<br>
    You say, "1"

    > say sign(0)<br>
    You say, "0"


::: seealso
- [ABS()]
- [BOUND()]
:::
# sin()
<!-- since: 0.9.0 -->
`sin(<angle>[, <angle type>])`

  Returns the sine of `<angle>`, which should be expressed in the given angle type, or radians by default.

  See [angles] for more on the angle type.


::: seealso
- [ACOS()]
- [ASIN()]
- [ATAN()]
- [COS()]
- [CTU()]
- [TAN()]
- [Angles]
- [ATAN2()]
- [COSH()]
:::
# sort()
<!-- since: 0.9.0 -->
`sort(<list>[, <sort type>[, <delimiter>[, <osep>]]])`

  This sorts a list of words. If no second argument is given, it will try to detect the type of sort it should do. If all the words are numbers, it will sort them in order of smallest to largest. If all the words are dbrefs, it will sort them in order of smallest to largest. Otherwise, it will perform a lexicographic sort.

  The second argument is a sort type. See [SORTING].

  The optional third argument gives the list's delimiter character. If not present, `<delimiter>` defaults to a space. The optional fourth argument gives a string that will delimit the resulting list; it defaults to `<delimiter>`.

  With the `mux_collation` @config option on, a sort with no sort type orders text as TinyMUX does, by letter first and lower case before upper case: `sort(b A a B)` is `a A b B`, where it is otherwise `A a b B`. See [compatibility config].


::: seealso
- [SORTBY()]
- [SORTKEY()]
- [SORTING]
- [UNIQUE()]
:::
# sortby()
<!-- since: 0.9.0 -->
`sortby([<obj>/]<attrib>, <list>[, <delimiter>[, <output separator>]])`

  This sorts an arbitrary list according to the ufun `<obj>`/`<attrib>`. This ufun should compare two arbitrary elements, %0 and %1, and return zero (equal), a negative integer (element 1 is less than element 2) or a positive integer (element 1 is greater than element 2), similar to the comp() function. Elements the ufun calls equal keep their order from `<list>`.

  A simple example, which imitates a normal alphabetic sort:<br>
    > &ALPHASORT test=comp(%0,%1)<br>
    > say sortby(test/ALPHASORT,foo bar baz)<br>
    You say, "bar baz foo"

  A slightly more complicated sort. #1 is "God", #2 is "Amby", "#3" is "Bob":<br>
    > &NAMESORT me=comp(name(%0),name(%1))<br>
    > say sortby(NAMESORT,#1 #2 #3)<br>
    You say, "#2 #3 #1"

  Warning: the function invocation limit applies to this function. If this limit is exceeded, the function will fail _silently_. List and function sizes should be kept reasonable.


::: seealso
- [anonymous attributes]
- [SORTING]
- [SORT()]
- [SORTKEY()]
:::
# sortkey()
<!-- since: 0.9.0 -->
`sortkey([<obj>/]<attrib>, <list>[, <sort type>[, <delimiter>[, <osep>]]])`

  This function creates a list of keys by passing every element of `<list>` into the ufun given in `<attrib>`. The list is then sorted according to the sorting method in `<sort type>`, or is automatically guessed (as per [SORTING]).

  This is equivalent to:<br>
    > &munge_sort me=sort(%0\[, `<sort type>`\])<br>
    > say munge(munge_sort, map(`<attrib>`, `<list>`), `<list>`)

  Only there is no risk with delimiters occurring within the list.

  A simple example, which sorts players by their names:<br>
    > @@ #1 is "God", #2 is "Amby", "#3" is "Bob"<br>
    > &KEY_NAME me=name(%0)<br>
    > say sortkey(key_name, #1 #2 #3)<br>
    You say, "#2 #3 #1"


::: seealso
- [anonymous attributes]
- [SORTING]
- [SORTBY()]
- [SORT()]
:::
# soundlike()
# soundslike()
<!-- since: 0.9.0 -->
`soundslike(<word>, <word>[, <hash type>])`<br>
`soundlike(<word>, <word>[, <hash type>])`

  The soundslike function returns 1 if the two words have the same hash code (see [soundex()] for information), which means, in general, if they sound alike. The hash type can be 'soundex' (Default) or 'phone' for a different algorithm that might give better results with some words.

  Examples:
```sharp
think soundslike(robin,robbyn)
1
think soundslike(robin,roebuck, phone)
0
```


::: seealso
- [soundex()]
:::
# space()
<!-- since: 0.9.0 -->
`space(<number>)`

  Prints `<number>` spaces. Useful for times when you want to be able to use lots of spaces to separate things. Same as `[repeat(%b, <number>)]`.

  Example:
```sharp
say a[space(5)]b
Amberyl says, "a     b"
```


::: seealso
- [REPEAT()]
:::
# spellnum()
<!-- since: 0.9.0 -->
`spellnum(<number>)`

  Given a number, return its written-out representation in words.

  Example:
```sharp
think spellnum(12345)
twelve thousand three hundred forty-five
```


::: seealso
- [ORDINAL()]
:::
# ordinal()
<!-- since: 0.9.0 -->
`ordinal(<integer>)`

  Given an integer, return its written-out ordinal representation in words.

  Example:
```sharp
think ordinal(1)
first
```


::: seealso
- [SPELLNUM()]
:::
# splice()
<!-- since: 0.9.0 -->
`splice(<list1>, <list2>, <word>[, <delimiter>[, <osep>]])`

  This function splices `<list1>` and `<list2>` together. `<list1>` and `<list2>` are space-separated lists of words.

  If a word in `<list1>` is the same as `<word>`, it is replaced by the word in the corresponding position in `<list2>`. Both lists must have the same<br>
  number of words. The result is joined by `<osep>`, the delimiter unless given; `@@` is none.

  Example:
```sharp
say splice(foo bar baz,eek moof gleep,bar)
You say, "foo moof baz"
```


::: seealso
- [MERGE()]
- [replace()]
- [TR()]
:::
# SQL Examples

  Example of using sqlescape() to prevent injection attacks:<br>
    > &SEL_GETID obj=SELECT id FROM mytable WHERE name = '\[sqlescape(%0)\]'<br>
    > &DOIT obj=$do *: think setq(0,sql(u(SEL_GETID,%0),~,|)); @@ More cmds

  Using mapsql() to format results:<br>
    > @@ Field, Type, Null?, Key?, Default, Extra<br>
    > &each_row me=align(<15 <15 <5 <5 <10 <14,%1,%2,%3,%4,%5,%6)<br>
    > &tabledesc me=mapsql(each_row,describe `[sqlescape(%0)]`,%r,1)<br>
    > think u(tabledesc,quotes)<br>
    Field           Type            Null  Key   Default    Extra<br>
    quoteid         int(11)               PRI              auto_increment<br>
    quote           text

    > &each_bb me=(%0) - %1 (%2)<br>
    > &query me=SELECT `name`, count(*) AS `total` FROM `bbs` GROUP BY `name` ORDER BY `name`<br>
    > think mapsql(each_bb, v(query), %r)<br>
    (1) - Announcements (5)<br>
    (2) - Advertisements (20)

  The same thing can be done using named arguments:<br>
    > &each_bb me=(%0) - \[r(name, args)\] (\[r(total, args)\])

  Using sql() to update fields:<br>
    > &update me=UPDATE `foo` SET `time` = '\[sqlescape(%0)\]' WHERE `loc` = '\[sqlescape(%1)\]'<br>
    > &foo me=$foo *: think sql(u(update, %0, %L),,0)%q0 rows updated.<br>
    > foo bar<br>
    5 rows updated.

# sqlescape()
<!-- since: 0.9.0 -->
`sqlescape(<string>)`

  This function performs SQL-server-implemented escaping of `<string>`. It's important to escape arbitrary data before passing it to the sql() and mapsql() functions, or @sql command, to prevent SQL injection attacks. Like sql(), it needs the SQL_OK power.

  Example:
```sharp
think sqlescape(You don't say)
You don\'t say
```

    OR

    You don''t say


  When used in an SQL query, the results of an sqlescape() function should be enclosed in single quotes.

  Anyone may use this function. If SQL is not enabled, it returns #-1 SQL IS NOT ENABLED.


::: seealso
- [SQL()]
- [MAPSQL()]
- [@sql]
- [@mapsql]
:::
# sqrt()
<!-- since: 0.9.0 -->
`sqrt(<number>)`

  Returns the square root of `<number>`. `<number>` cannot be negative.


::: seealso
- [ROOT()]
:::
# squish()
<!-- since: 0.9.0 -->
`squish(<string>[, <character>])`

  This function removes the leading and trailing `<character>`s from `<string>`, and condenses all inter-word `<character>`s to a single`<character>`. If no character is given, a space is used.

  Examples:
```sharp

    > say squish(%b%bfoo bar%b%bbaz blech%b%b%beek%b)
    You say, "foo bar baz blech eek"
    > say squish(||a|| b|c|d|, |)
    You say, "a| b|c|d"
```


::: seealso
- [TRIM()]
:::
# starttime()
# restarttime()
# restartsecs()
<!-- since: 0.9.0 -->
`starttime()`<br>
`restarttime()`<br>
`restartsecs()`

  starttime() returns the time the MUSH was last started, and restarttime() returns the time it was last restarted, including @shutdown/reboots. The times are in the same format as time(). restartsecs() returns the restart time in seconds since 1970, as secs() does; it comes from TinyMUX.

  Example:
```sharp
> say starttime()%r[restarttime()]
You say, "Sat Dec  7 00:09:13 1991
Sat Dec  7 00:09:13 1991"
> @shutdown/reboot
> say starttime()%r[restarttime()]
You say, "Sat Dec  7 00:09:13 1991
Tue Sep 22 13:54:04 2015"
```


::: seealso
- [CONVTIME()]
- [RESTARTS()]
:::
# restarts()
<!-- since: 0.9.0 -->
`restarts()`

  Returns the number of times the server has been rebooted with @shutdown/reboot since the last full startup.


::: seealso
- [STARTTIME()]
- [RESTARTSECS()]
- [UPTIME()]
:::
# ssl()
<!-- since: 0.9.0 -->
`ssl(<player|descriptor>)`

  This function returns 1 if the player is using an SSL connection, and 0 otherwise. If SSL connections are disabled, it always returns 0. You must be See_All to use this function on another player.


::: seealso
- [TERMINFO()]
- [CLIENTZONE()]
:::
# step()
<!-- since: 0.9.0 -->
`step([<obj>/]<attr>, <list>, <step>[, <delim>[, <osep>]])`

  This function is similar to map(), except you can pass up to 30 elements of the list at a time, in %0-%9 and %`<10>`-%`<29>` (or r(10,args)-r(29,args)). `<step>` must be between 1 and 30. A step of 1 calls the attribute once per element with %1 unset. If the elements of the list can't be split up evenly, the last evaluation will run with some of the registers unset; the %+ substitution or the registers() function can be used to see which/how many are set.

  Example:
```sharp
&foo me=%0 - %1 - %2
think step(foo, a b c d e, 3,, %r)
a - b - c
d - e -
```

  Using registers() to avoid extra delimiters:<br>
    > &foo me=iter(sort(registers(,args),n),r(%i0,args),,%b-%b)<br>
    > think step(foo, a b c d e, 3,, %r)<br>
    a - b - c<br>
    d - e


::: seealso
- [STEPARGS()]
- [MAP()]
- [iter()]
- [fold()]
- [anonymous attributes]
- [REGISTERS()]
- [MIX()]
- [while()]
:::
# stepargs()
<!-- since: 0.9.0 -->
`stepargs([<obj>/]<attr>, <list>, <names>[, <delim>[, <osep>]])`

  stepargs() is step() with named arguments. `<names>` is a space-separated list of up to 30 names; the list is taken that many elements at a time, and each element is passed under the name in its place, read with `%<name>` or r(`<name>`, args). The attribute gets no %0-%9. If the elements can't be split up evenly, the last names of the last call are unset. A name may appear only once; an empty or repeated name list returns `#-1 ARGUMENT NAME INVALID`.

  Example:
```sharp
&ROW me=%<name> has %<count> [if(eq(%<count>,1),post,posts)].
think stepargs(ROW, Bob 3 Alice 1, name count,, %r)
```
Output: `Bob has 3 posts.` and `Alice has 1 post.`, one per line.

::: seealso
- [STEP()]
- [UARGS()]
- [substitutions]
- [named arguments]
:::
# stddev()
<!-- since: 0.9.0 -->
`stddev(<number1>[, ... , <numberN>])`

  Returns the sample standard deviation of its arguments.


::: seealso
- [AVG()]
- [MEDIAN()]
- [LMATH()]
- [MEAN()]
:::
# strfirstof()
# strallof()
<!-- since: 0.9.0 -->
`strfirstof(<expr>[, ... , <exprN>], <default>)`<br>
`strallof(<expr>[, ... , <exprN>], <osep>)`<br>
`strfirstof(<expr>)`<br>
`strallof(<expr>)`

  strfirstof() returns the first `<expr>` which evaluates to a non-empty string (a string at least 1 character long). If all `<expr>`s evaluate empty, `<default>` is returned instead.

  strallof() returns all `<expr>`s which evaluate to non-empty strings, with each expression separated by `<osep>`. With one argument, as TinyMUX takes it, that argument is the only `<expr>`; strfirstof() with one returns it.

  Examples:
```sharp
say strfirstof(,  ,@@(Nothing),foo,default)
You say, "foo"
```

    > say strfirstof(get(%#/fullname), u(%#/ansiname), %n)<br>
    You say, "Mike"

    > say strallof(,  ,foo,@@(Nothing),%b,bar|baz,#-1,|)<br>
    You say, "foo| |bar|baz|#-1"


::: seealso
- [ALLOF()]
- [FIRSTOF()]
- [FIRST()]
- [STRLEN()]
- [CAT()]
- [DEFAULT()]
:::
# strinsert()
<!-- since: 0.9.0 -->
`strinsert(<string>, <position>, <insert>)`

  This function returns `<string>`, with `<insert>` added before the `<position>` character in `<string>`. Note that the first character in `<string>` is numbered 0, not 1.

  If `<position>` is less than 0, an error is returned. If `<position>` is greater than the length of `<string>`, `<insert>` is appended to it.

  Examples:
```sharp
think strinsert(barbaz, 0, foo)
foobarbaz
think strinsert(Myname, 2, %b)
My name
```


::: seealso
- [STRDELETE()]
- [INSERT()]
- [STRREPLACE()]
- [DELETE()]
- [LINSERT()]
:::
# strip()
<!-- since: 0.9.0 -->
`strip(<string>[, <characters>[, <keep>]])`

  Removes every one of `<characters>` from `<string>`, wherever it appears. Case matters. When `<keep>` is 1, it keeps only those characters instead. Without `<characters>`, it returns `<string>` without its markup, as stripansi() does. Either way the result has no markup.

  Examples:
```sharp
think strip(This is a test, is)
Th  a tet
think strip(abcdefgABCDEFG, azGy!7$B)
bcdefgACDEF
think strip(This is a test,is,1)
isiss
```

::: seealso
- [STRIPANSI()]
- [EDIT()]
- [TR()]
:::
# stripaccents()
<!-- since: 0.9.0 -->
`stripaccents(<string>[, <smart>])`

  Returns the string with accented characters converted to non-accented. As with the accent() function, this assumes the ISO 8859-1 character set.

 If the second argument is true, it does more a intelligent conversion that might result in one character being turned into several. When it's false, or not given, one character in the input string corresponds to one character in the result.


::: seealso
- [accent()]
- [@nameaccent]
- [ACCNAME()]
- [STRIPANSI()]
- [RENDER()]
- [CHARSET]
- [STANDIN()]
:::
# stripansi()
<!-- since: 0.9.0 -->
`stripansi(<string>)`

  Returns the string with all ansi and HTML codes removed. Marked list separators stay marked: see [list separators].


::: seealso
- [STRIPACCENTS()]
- [ansi()]
- [TAG()]
- [RENDER()]
- [piping]
- [STRIP()]
- [TRANSLATE()]
:::

# displaywidth()
<!-- since: 0.9.0 -->
`displaywidth(<string>)`

  Returns the terminal columns occupied by the text, ignoring its markup. A wide CJK character occupies two columns. Combining marks add no columns; joined emoji are measured as whole clusters by MarkupString. Empty text returns 0. Control characters such as tabs and newlines occupy no columns. This is the same as `strlen(<string>,0)`; plain [STRLEN()] also counts each control character as one.

  A display column differs from a Unicode scalar (one code point), a grapheme cluster (a base plus its combining marks, or a joined emoji sequence), and a UTF-16 code unit (the indexing unit used by the .NET string API). Use [GRAPHEMECOUNT()] and [GRAPHEMES()] for cluster operations. These functions do not normalize or repair text.

  Examples: `displaywidth(chr(30028))` returns `2`; `graphemecount(chr(30028))` returns `1`. `chr(30028)` is a wide CJK character.

::: seealso
- [STRLEN()]
- [GRAPHEMECOUNT()]
- [GRAPHEMES()]
- [PRINTF()]
:::

# graphemecount()
<!-- since: 0.9.0 -->
`graphemecount(<string>)`

  Returns the number of extended grapheme clusters in the text, ignoring markup. Combining accents, emoji modifiers, joined emoji, and paired flag indicators remain with their cluster. Empty text returns 0. Segmentation follows the released MarkupString library and the runtime Unicode rules, so the original composed or decomposed spelling is retained.

  Examples: `graphemecount(e[chr(769)])` returns `1`, an e and its combining accent; `graphemecount([chr(128105)][chr(8205)][chr(128105)][chr(8205)][chr(128103)][chr(8205)][chr(128102)])` returns `1`, a family emoji built from four emoji and three zero-width joiners.

::: seealso
- [DISPLAYWIDTH()]
- [GRAPHEMES()]
- [STRDISTANCE()]
:::

# graphemes()
<!-- since: 0.9.0 -->
`graphemes(<string>[, <output-separator>])`

  Inserts the output separator between whole grapheme clusters, retaining ANSI, HTML, and custom markup. The default separator is one space. Any separator text is accepted, including multiple characters and markup; an explicitly empty separator returns the original text with its markup. Empty input returns empty output. No separator is inserted before the first or after the last cluster, and existing spaces in the input remain clusters. There is no escaping or quoting of clusters containing the separator; choose a separator suitable for your data.

  Examples: `graphemes(e[chr(769)][chr(30028)],|)` returns the accented e, a `|`, then the CJK character; `graphemes(e[chr(769)][chr(30028)],)` returns its input unchanged.

  All three Unicode functions take normally evaluated arguments and use the usual function invocation and recursion limits. The evaluator permits at most 5,242,880 UTF-16 code units per function result. GRAPHEMES checks the expanded length before constructing its output and returns `#-1 OUTPUT EXCEEDED MAXIMUM SIZE` if it would exceed that ceiling. Cluster length itself has no separate fixed limit. Text is not normalized; malformed UTF-16 is retained under the library's segmentation policy.

::: seealso
- [DISPLAYWIDTH()]
- [GRAPHEMECOUNT()]
- [FLIP()]
- [LCAT()]
- [STRDISTANCE()]
:::

# strlen()
<!-- since: 0.9.0 -->
`strlen(<string>[, <count controls>])`

  Returns terminal display columns, ignoring markup. Wide CJK characters count as two columns and combining marks add no columns. Use [GRAPHEMECOUNT()] to count whole grapheme clusters.

  By default each control character, such as a tab (`%t`) or a newline (`%r`), counts as one, as it does in PennMUSH. If `<count controls>` is false, control characters count as zero, because they take up no columns. That matches [DISPLAYWIDTH()]. If `<count controls>` is true or omitted, the default applies.

  Examples:
```sharp
say strlen(foobar)
You say, "6"
say strlen(a%tb)
You say, "3"
say strlen(a%tb,0)
You say, "2"
```


::: seealso
- [WORDS()]
- [STRFIRSTOF()]
- [STRLENRAW()]
:::
# strmatch()
<!-- since: 0.9.0 -->
`strmatch(<string>, <pattern>[, <register list>])`

  This function matches `<pattern>` against the entire `<string>`. It returns 1 if it matches and 0 if it doesn't. It is not case-sensitive, and `<pattern>` may contain wildcards.

  If `<register list>` is given, there is a side-effect: Wildcards and patterns are stored in q-registers, in the order they are given. `<register list>` is a space-separated list of register names.

  Examples:
```sharp
say strmatch(Foo bar baz, *Baz)
You say, "1"
```

    > say strmatch(Foo bar baz,*Foo)<br>
    You say, "0"

    > say strmatch(Foo bar baz,*o*a*)<br>
    You say, "1"

    > say strmatch(foo:bar,*:*,0 1)/%q0/%q1<br>
    You say, "1/foo/bar"

    > say strmatch(foo:bar=baz,*:*=*,L1 L2 right)/%q`<L1>`/%q`<L2>`/%q`<right>`<br>
    You say, "1/foo/bar/baz"


::: seealso
- [COMP()]
- [element()]
- [setq()]
- [R()]
- [WILDCARDS]
:::
# strmem()
<!-- since: 0.9.0 -->
`strmem(<string>)`

  Returns how many bytes `<string>` takes in UTF-8, without markup. For plain ASCII text it is the same as strlen(); a character outside ASCII takes 2 to 4 bytes.

  Examples:
```sharp
think strmem(This is a test)
14
think strmem(chr(233))
2
```

::: seealso
- [STRLEN()]
:::
# strreplace()
<!-- since: 0.9.0 -->
`strreplace(<string>, <start>, <length>, <text>)`

  Returns `<string>` with the `<length>` characters starting at `<start>` replaced by `<text>`. As with most other string functions, the first character is at position 0.

  If `<start>` is less than 0, an error is returned, and if `<start>` is greater than the length of `<string>`, `<string>` is returned.

  strreplace() attempts to preserve ansi: if `<text>` contains ansi, it will be kept the same. If `<text>` contains no ansi, but `<string>` does, `<text>` will be inserted with the same ansi as the text it replaces. To force `<text>` to be inserted with no ansi, even if `<string>` has ansi, wrap it in ansi(n,....).

  Examples:
```sharp
say strreplace(abcXYZgh, 3, 3, def)
You say, "abcdefgh"
```

    > think strreplace(Fix teh typo, 4, 3, the)<br>
    Fix the typo


::: seealso
- [STRDELETE()]
- [STRINSERT()]
- [LDELETE()]
- [LREPLACE()]
- [DELETE()]
- [replace()]
:::
# sub()
<!-- since: 0.9.0 -->
`sub(<number1>, <number>[, ... , <number>])`

  sub() subtracts `<number>` from `<number1>`. If more than one `<number>` argument is given, each is subtracted from the result of the previous subtraction in turn. The result of the final subtraction is returned.


::: seealso
- [ADD()]
- [DEC()]
- [LMATH()]
- [VSUB()]
- [INC()]
:::
# subj()
# %s
<!-- since: 0.9.0 -->
`subj(<object>)`

  Returns the subjective pronoun - he/she/it - for an object. You can also use the %s substitution to get the subjective pronoun of the enactor.


::: seealso
- [APOSS()]
- [OBJ()]
- [POSS()]
:::
# reswitch()
# reswitchi()
# reswitchall()
# reswitchalli()
<!-- since: 0.9.0 -->
`reswitch(<str>, <re1>, <list1>[, ... , <reN>, <listN>][, <default>])`<br>
`reswitchall(<str>, <re1>, <list1>[, ... , <reN>, <listN>][, <default>])`<br>
`reswitchi(<str>, <re1>, <list1>[, ... , <reN>, <listN>][, <default>])`<br>
`reswitchalli(<str>, <re1>, <list1>[, ... , <reN>, <listN>][, <default>])`

  These functions are just like switch() except they compare `<string>` against a series of regular expressions, not wildcard patterns.

  reswitch() and reswitchall() are case-sensitive.

  reswitch() and reswitchi() return the `<list>` which corresponds to the first matched `<re>`, while reswitchall() and reswitchalli() return the `<list>`s corresponding to all matched `<re>`s. If no `<re>`s match, all four functions return `<default>`.

  In the `<list>` that is evaluated, or the `<default>`, "#$" stands for `<str>`, as it does in switch(). You can also use $N in `<list>` to refer to the Nth subpattern which matched in `<re>`, with $0 being the entire matching string. Use $`<name>` (the '<>' are literal) to refer to named subpatterns.


::: seealso
- [switch()]
- [regmatch()]
- [REGEDIT()]
- [regexp]
:::
# Switch Wildcards
  @switch, @select, switch(), and switchall() normally do wildcard matching between their first argument and the `<expr>`ession arguments, with the normal * and ? special characters. However, if one of the `<expr>`essions starts with "`<" or ">`", a less-than or greater-than check is done instead of wildcard matching for that pair.

  switch(X, >Y, A, B) returns A if X is greater than Y, and B if it's not.<br>
  switch(X, >=Y, A, B) returns A if X is greater than or equal to Y, and B if it's not.

  switch(X, <Y, A, B) returns A if X is less than Y, and B if it's not.<br>
  switch(X, <=Y, A, B) returns A if X is less than or equal to Y, and B if it's not.

  If X and Y are numbers, the test is like using gt()/lt() or gte()/lte().

  If X and Y are non-numeric strings, the result of comp(X,Y) is used to determine which string is alphabetically before (less than) the other.

  If you need to have a leading `< or >` that's treated like a normal character in a wildcard match, use `\\<` or `\\>` (the \\ will turn into \ when the argument is evaluated, and then that single \ will stop the greater/less than check).


::: seealso
- [WILDCARDS]
- [@switch]
:::
# stext()
# slev()
# %$
# %$0
<!-- since: 0.9.0 -->
`slev()`<br>
`stext([<n>])`<br>
  `%$<n>`

  slev() returns the current nesting depth of switch*(), case*(), reswitch*(), if(), ifelse() and @switch/@selects. An if() or ifelse() counts while its branch runs, with its evaluated condition as the `<string>`. stext() returns the `<string>` being matched for the current switch, or the `<n>`th switch where n=0 is the current switch, n=1 is the switch the current switch is nested in, and so on. Unlike the "#$" token, which names the outermost switch it is written in, it can name any level.

  stext(L) returns the `<string>` for the outermost switch, and is equivalent to stext(slev()). `%$<n>` is equivalent to stext(`<n>`), for `<n>`s of 0-9 or L.

  Examples:
```sharp
&cmd.whois me=$whois *: @pemit %#=switch(pmatch(%0),#-*, I don't know '%0', '%0' is %$0)
@switch foo=f*, say switch(bar, b*,%$1 %$0!)
You say, "foo bar!"
```


::: seealso
- [switch()]
- [RESWITCH()]
- [@switch]
:::
# t()
<!-- since: 0.9.0 -->
`t(<expression>)`

  Returns 1 if `<expression>` is a true boolean value, and 0 otherwise. The definitions of true and false vary depending on the value of the 'tiny_booleans' @config option. See [boolean values] for details.


::: seealso
- [NOT()]
- [IF()]
- [COND()]
- [@break]
- [OR()]
- [AND()]
- [Bang Notation]
- [boolean values]
:::
# table()
<!-- since: 0.9.0 -->
`table(<list>[, <field width>[, <line length>[, <delimiter>[, <osep>[, <fill>]]]]])`

  This function returns the elements of `<list>` in a tabular format. All other parameters are optional. `<field width>` specifies how wide each table entry is allowed to be, and defaults to 10. If `<field width>` begins with a "`<", it is left-aligned. ">`" makes it right-aligned, and "-" makes it centered. Elements longer than `<field width>` are truncated to fit.

  `<line length>` is how wide a table row can be, and defaults to 78. `<delimiter>` is the delimiter used in `<list>`, and defaults to a space. `<osep>` is a single character to be used between entries in the table, and also defaults to a space. `<fill>` pads each entry in place of spaces.

```sharp
think table(a b c,3,8,%b,|,.)
a..|b..
c..
```

  Examples:
```sharp
think table(a b areallylongone d)
a          b          areallylon d
```

    > think table(the quick brown fox, 10, 25, , |)<br>
    the       |quick<br>
    brown     |fox


::: seealso
- [align()]
:::
# tan()
<!-- since: 0.9.0 -->
`tan(<angle>[, <angle type>])`

  Returns the tangent of `<angle>`, which should be expressed in the given angle type, or radians by default. See HELP ANGLES for more information.


::: seealso
- [ACOS()]
- [ASIN()]
- [ATAN()]
- [COS()]
- [CTU()]
- [SIN()]
- [Angles]
- [ATAN2()]
- [COSH()]
:::
# tel()
<!-- since: 0.9.0 -->
`tel(<object>, <destination>[, <silent>[, <inside>]])`

  This function will teleport `<object>` to `<destination>`, exactly as @teleport `<object>`=`<destination>`. `<silent>` is an optional boolean that, if true, makes the function act like @teleport/silent. `<inside>` is an optional boolean that, if true, makes the function act like @teleport/inside.


::: seealso
- [@teleport]
- [MOVE()]
:::
# JSON Functions
  JSON functions are used to create and modify JSON objects.

|                   |                   |                   |                   |
|-------------------|-------------------|-------------------|-------------------|
| [ISJSON()]        | [JSON()]          | [JSON_ARRAY()]    | [JSON_FILL()]     |
| [JSON_GET()]      | [JSON_GROUP_BY()] | [JSON_MAP()]      | [JSON_MERGE()]    |
| [JSON_MOD()]      | [JSON_QUERY()]    | [JSON_WALK()]     | [APPFIELDS()]     |

  For JSON graphs, see [graph functions json graphs]: [JSON_GRAPH_REACH()], [JSON_GRAPH_PATH()], [JSON_GRAPH_FOLD()], [JSON_GRAPH_COMPONENTS()], [GRAPH_JSON()] and [JSON_TREE_GRAPH()].

  oob() sends a JSON object to GMCP and WebSocket connections, and wsjson() embeds one in a line for WebSocket connections. gmcpsupports() says which GMCP packages a client asked for, and exitmap() builds the exits object a client's mapper reads.

|                  |                  |                  |                  |
|------------------|------------------|------------------|------------------|
| [EXITMAP()]      | [GMCPSUPPORTS()] | [OOB()]          | [WSJSON()]       |

::: seealso
- [JSON PATHS]
:::
# isjson()
<!-- since: 0.9.0 -->
`isjson(<text>[, <type>])`

  This function returns 1 if its argument is valid JSON, 0 if not. With a `<type>` it also asks what the JSON is: `string`, `number`, `object`, `array`, `true`, `false`, `null` or `boolean`. Any other type returns `#-1 UNKNOWN JSON TYPE`.

  Examples:
```sharp
think isjson(1)
1
think isjson(true)
1
think isjson(unquoted)
0
think isjson("quoted")
1
```


::: seealso
- [json()]
:::
# json_group_by()
<!-- since: 0.9.0 -->
`json_group_by([<object>/]<attribute>, <list>[, <delimiter>])`

  json_group_by() buckets the elements of `<list>` by a computed key: `<attribute>` (or a #lambda) is evaluated once per element (the element passed as %0, as in filter() and map()), and its result becomes that element's group key. The result is a JSON object mapping each key, in first-seen order, to a JSON array of the elements that produced it.

  Because the key is computed by an attribute, it can be anything derived from the element: an attribute fetched off a dbref, a substring, a classification. An empty list yields {}. Use json_query() to take the result apart.

  Example: group the contents of a room by faction:
```sharp
> &FACTIONOF me=get(%0/FACTION)
> think json_group_by(FACTIONOF, lcon(here))
{"Rebels":["#12","#40"],"Empire":["#7"]}
```


::: seealso
- [json()]
- [json_array()]
- [json_query()]
- [FILTER()]
- [MAP()]
- [CHAIN()]
:::
# JSON Paths

  json_mod() and the extract argument for json_query() take a path string that describes what part of a JSON object or array to act on. All paths start with a $ to indicate the base JSON value, and 0 or more specifiers in the following formats:

  .FIELD - the name of a field in a JSON object.<br>
  `[N]`    - the Nth element of a JSON array. Note that the brackets need to be escaped.


::: seealso
- [json_mod()]
- [json_query()]
- [JSON FUNCTIONS]
:::
# testlock()
<!-- since: 0.9.0 -->
`testlock(<key>, <victim>)`

  testlock() returns 1 if the `<victim>` would pass the lock defined in `<key>` as run by the caller, and 0 if it would fail.

  testlock() evaluates the lock from the caller's perspective.

  A `role^` or `perm^` key needs a `<victim>` whose roles you may see (see [roles seeing]). For anyone else testlock() returns `#-1 PERMISSION DENIED`.

  Example:
```sharp
think testlock(TYPE^PLAYER&FLAG^WIZARD, *Gandalf)
1
think testlock(TYPE^PLAYER&FLAG^WIZARD, *Bilbo)
0
Note: You can escape the first character of <key> using double back slashes, for example, to check if a player has an attribute named +FOO with a value of BAR
think testlock(\\+FOO:BAR,*Walker)
0
```



::: seealso
- [LOCKING]
- [LOCK()]
- [ELOCK()]
- [LOCKFILTER()]
- [locktypes]
- [LOCKENCODE()]
:::
# etime()
<!-- since: 0.9.0 -->
`etime(<seconds>[, <width>[, <precision>]])`

  This function formats a number of seconds using the same rules as the 'On for' and 'Idle' columens in WHO's output. The optional `<width>` argument controls the maximum size of the returned string.

  The elapsed time is split into years, weeks, days, hours, minutes and seconds fields. As many non-zero fields as can fit into `<width>` characters are used, in that order. If all fields are 0, seconds are displayed.

  Examples:
```sharp
think etime(59)
59s
think etime(60)
1m
think etime(61)
1m  1s
think etime(61, 5)
1m
```


::: seealso
- [etimefmt()]
- [TIMESTRING()]
- [STRINGSECS()]
:::
# timestring()
<!-- since: 0.9.0 -->
`timestring(<seconds>[, <pad flag>[, <precision>]])`

  The timestring function takes a number of seconds as input and returns the amount of time formatted into days, hours, minutes, and seconds. If `<pad flag>` is 1, all time periods will be used even if the number of seconds is less than a day, hour, or minute. If `<pad flag>` is 2, all numbers will be 2 digits long.

  Examples:
```sharp
say timestring(301)
You say, " 5m  1s"
say timestring(301,1)
You say, "0d  0h  5m  1s"
say timestring(301,2)
You say, "00d 00h 05m 01s"
```


::: seealso
- [STRINGSECS()]
- [CONVSECS()]
- [ETIME()]
- [etimefmt()]
- [EXPTIME()]
- [time()]
:::
# stringsecs()
<!-- since: 0.9.0 -->
`stringsecs(<timestring>[, <precision>])`

  The stringsecs() function takes a string of the form produced by timestring() or etime() and converts it back into seconds.

  Examples:
```sharp
say stringsecs(5m 1s)
You say, "301"
```

    > say stringsecs(3y 2m 7d 5h 23m)<br>
    You say, "95232300"


::: seealso
- [TIMESTRING()]
- [etimefmt()]
- [CONVTIME()]
- [ETIME()]
:::
# timezone()
<!-- since: 1.1.1 -->
`timezone(<object>)`

  Returns the time zone time(`<object>`) uses, as its TZ attribute names it: the object's own TZ, or, for a player with none, the TZ of the player's account. It reads TZ as get() does. It returns nothing when neither has a TZ, which is when time() uses the server's zone. `<object>` may also be an account, `#acct:<key>`.

  A TZ that is not visual is read only by those who may examine its holder. To anyone else timezone() returns #-1 NO PERMISSION TO GET ATTRIBUTE, and time() uses the server's zone. A player whose own TZ you may not read does not show you the account's either.

  Example, for a player whose account keeps the zone:
```sharp
think timezone(*Ariel)
Europe/Paris
```

::: seealso
- [time()]
- [timezones]
- [accounts attributes]
:::
# tr()
<!-- since: 0.9.0 -->
`tr(<string>, <find>, <replace>)`

  This function translates every character in `<string>` that exists in `<find>` to the character at an identical position in `<replace>`. Ranges of characters separated by -'s are accepted. `<find>` and `<replace>` must be the same length after expansion of ranges. If a character exists more than once in `<find>`, only the last instance will be counted. The example below is the common ROT-13 algorithm for lower case strings, demonstrated with every letter explicitly listed, and with the equivalent but briefer character ranges. Literal -'s can be in `<find>` and `<replace>` if they are the first or last characters in the arguments.

   Examples:
```sharp
say tr(hello,abcdefghijklmnopqrstuvwxyz,nopqrstuvwxyzabcdefghijklm)
You say, "uryyb"
say tr(uryyb, a-z, n-za-m)
You say, "hello"
```


::: seealso
- [MERGE()]
- [SPLICE()]
- [STRIP()]
:::
# trigger()
<!-- since: 0.9.0 -->
`trigger(<object>/<attribute>[, <arg0>[, ... <argN>]])`

  Does what `@trigger/quiet <object>/<attribute>=<arg0>,...` does, and returns nothing.

  trigger() is off unless the `mux_queue_functions` @config option is on; while it is off, trigger() returns `#-1 FUNCTION DISABLED`. A function that queues actions does work while it is only meant to work out a value, so SharpMUSH keeps queueing in commands. Importing a TinyMUX database turns the option on. trigger() is also refused when you may not use @trigger, and when side-effect functions are turned off.

  Example, with `mux_queue_functions` on:
```sharp
&GREET me=think Hello, %0!
think trigger(me/GREET, world)
Hello, world!
```

::: seealso
- [@trigger]
- [VERB()]
- [compatibility config]
:::
# trunc()
# val()
<!-- since: 0.9.0 -->
`trunc(<string>)`

  This function truncates floating point numbers to integers. It can also be used to return the leading numeric prefix of a string. If `<string>` does not start with a number, 0 is returned.

  Examples:
```sharp
say trunc(3.141593)
You say, "3"
say trunc(101Dalmations)
You say, "101"
```

  val() is an alias for trunc().


::: seealso
- [ROUND()]
- [BOUND()]
- [LEFT()]
:::
# type()
<!-- since: 0.9.0 -->
`type(<object>)`

  This function returns the type of an object - one of PLAYER, THING, EXIT or ROOM - or #-1 if the object can't be found.

  Examples:
```sharp
@create Test
think type(Test)
THING
think type(me)
PLAYER
think type(here)
ROOM
```


::: seealso
- [HASTYPE()]
- [TYPES OF OBJECTS]
- [KEEPTYPE()]
:::
# ucstr()
# ucstr2()
<!-- since: 0.9.0 -->
`ucstr(<string>)`<br>
`ucstr2(<string>)`

  Returns `<string>` with all letters converted to uppercase.

  ucstr2() does the same thing except that ansi colors and other markup are stripped, and the returned string might be a different length.

  Example:
```sharp
say ucstr(Foo BAR baz)
You say, "FOO BAR BAZ"
say ucstr2(gr[chr(252)]n)
```

  The second example says "GRUN" with an umlaut on the U; `chr(252)` is u with an umlaut.


::: seealso
- [LCSTR()]
- [CAPSTR()]
:::
# udefault()
# uldefault()
<!-- since: 0.9.0 -->
`udefault([<object>/]<attribute>, <default case>[, <arg0>[, ... , <arg29>]])`<br>
`uldefault([<object>/]<attribute>, <default case>[, <arg0>[, ... <arg29>]])`

  If the given `<attribute>` on `<object>` (or the caller, if no `<object>` is given) exists, the attribute is evaluated, and the result returned. Up to thirty `<arg>`s can be passed to the attribute, as per ufun().

  If the attribute does not exist, `<default case>` is evaluated and returned instead. The `<default case>` is not evaluated if the attribute exists. An attribute you may not read or evaluate is refused with `#-1 NO PERMISSION TO GET ATTRIBUTE` or `#-1 PERMISSION DENIED`, as ufun() refuses it.

  uldefault() saves the global q-registers (%q0-%q9, %qa-%qz, etc) before evaluation, and restores them afterwards, as per ulocal().

  Examples:
```sharp
&TEST me=center(%0,5,*)
say udefault(Test,-- BOOM --,ACK)
You say, "*ACK*"
&TEST me
say udefault(me/Test,-- BOOM --,ACK)
You say, "-- BOOM --"
```


::: seealso
- [GET()]
- [EVAL()]
- [u()]
- [DEFAULT()]
- [EDEFAULT()]
- [ulocal()]
- [LOCALIZE()]
- [u2default()]
:::
# unique()
<!-- since: 0.9.0 -->
`unique(<list>[, <sort type>[, <delim>[, <osep>]]])`

  unique() returns a copy of `<list>` with consecutive duplicate items removed. It does not sort the list. The optional `<sort type>` describes what type of data is in the list; see [SORTING] for details. If no type is given, the elements are compared as strings. Elements of `<list>` are separated by `<delim>`, which defaults to a space. Each element of the output is separated by `<osep>`, which defaults to `<delim>`. With the type `keep`, every repeat goes, not only neighbours.

  Examples:
```sharp
think unique(a b b c b)
a b c b
think unique(a b b c b, keep)
a b c
think unique(1 2 2.0 3, f)
1 2 3
think unique(1|2|3|3, n, |, _)
1_2_3
```


::: seealso
- [SETUNION()]
- [SORT()]
:::
# unpack()
<!-- since: 0.9.0 -->
`unpack(<string>[, <radix>[, <baseconv digits>]])`

  Reads `<string>` as an integer in base `<radix>`, which is 2 to 64 and defaults to 64, and returns it in decimal. It uses pack()'s digits, so upper and lower case are different digits. A leading `-` makes the number negative. A character that is not a digit of `<radix>` returns #-1 NUMBER IS NOT VALID FOR INPUT RADIX; RhostMUSH reads up to that character instead.

  When `<baseconv digits>` is true, it reads baseconv()'s digits instead, as baseconv(<string>,<radix>,10) does.

  Examples:
```sharp
think unpack(FF,16)
255
think unpack(3$)
255
think unpack(ff,16,1)
255
think unpack(ff,16)
#-1 NUMBER IS NOT VALID FOR INPUT RADIX
```


::: seealso
- [PACK()]
- [BASECONV()]
:::
# unmark()
<!-- since: 0.9.0 -->
`unmark(<string>)`

  Returns `<string>` with its marked list separators unmarked and its colour kept, so nothing in it splits a list on a marked delimiter. Use it on text a player typed before it goes into a list: a player can write `%*<|>` in a command's arguments as they can write colour. secure() and escape() unmark their text too. See [list separators].

  Examples:
```sharp
think words(a%*<|>b, %*<|>)
2
think words(unmark(a%*<|>b), %*<|>)
1
```


::: seealso
- [list separators]
- [SECURE()]
- [ESCAPE()]
- [DECOMPOSE()]
:::
# v()
# v-function
<!-- since: 0.9.0 -->
`v(<variable>)`<br>
`v(<integer>)`<br>
`v(<attribute>)`

  The first form of this function returns the value of the `<variable>` %-sub. In most cases, using the %-sub is preferable. Not all %-subs are accessible this way; only the following `<variable>`s are valid:

    0-9, #, @, !, n, l, and c.

  Unlike %-subs, the v() function is not case-sensitive: v(n) and v(N) are both equivalent to %n (whereas %N is equivalent to `[capstr(%n)]`).

  v() can also return the value of stack registers %0 through %9: v(0) is equivalent to %0. A number of two or more digits, such as v(10), is treated as an attribute name; use %`<10>` or r(10,args) for argument 10 and higher.

  The final form of this function is equivalent to get(me/`<attribute>`), but is usually slightly more efficient.


::: seealso
- [STACK]
- [registers]
- [%]
- [GET()]
- [R()]
- [attributes]
:::
# vadd()
<!-- since: 0.9.0 -->
`vadd(<vector1>, <vector2>[, <delimiter>[, <osep>]])`

  Returns the sum of two vectors. A vector is a list of numbers separated by spaces or `<delimiter>`.

  > think vadd(1 2 3, 4 5 6)<br>
  5 7 9<br>
  > think vadd(0|0|0, 1|2|3, |)<br>
  1|2|3


::: seealso
- [Vector functions]
:::
# vcross()
<!-- since: 0.9.0 -->
`vcross(<vector1>, <vector2>[, <delimiter>[, <osep>]])`

  Returns the 3-dimensional vector that is the cross product of its 3-dimensional argument vectors. The cross product is defined as:

   x = Ay * Bz - By * Az<br>
   y = Az * Bx - Bz * Ax<br>
   z = Ax * By - Bx * Ay

  > think vcross(4 5 6, 7 8 9)<br>
  -3 6 -3


::: seealso
- [Vector functions]
:::
# vdim()
<!-- since: 0.9.0 -->
`vdim(<vector>[, <delimiter>])`

  Returns the dimensionality of a vector.

  > think vdim(1 2 3 4)<br>
  4


::: seealso
- [Vector functions]
:::
# vdot()
<!-- since: 0.9.0 -->
`vdot(<vector1>, <vector2>[, <delimiter>[, <osep>]])`

  Returns the dot product of two vectors. A dot product is the sum of the products of the corresponding elements of the two vectors, e.g. vdot(a b c,d e f) = ad + be + cf. The vectors must be of the same length.

  > think vdot(1 2 3, 2 3 4)<br>
  20


::: seealso
- [Vector functions]
:::
# verb()
<!-- since: 0.9.0 -->
`verb(<victim>[, <actor>[, <what>, <whatd>, <owhat>, <owhatd>, <awhat>[, <arg0>, ... <argN>]]])`

  Does what `@verb <victim>=<actor>,<what>,...` does, with the same arguments in the same order, and returns nothing. `<actor>` defaults to the enactor.

  Like trigger(), verb() is off unless the `mux_queue_functions` @config option is on, and returns `#-1 FUNCTION DISABLED` while it is off, because `<awhat>` is queued. It is also refused when you may not use @verb, and when side-effect functions are turned off.

  Example, with `mux_queue_functions` on:
```sharp
&XTEST obj=You test the object.
&OXTEST obj=tests the object.
think verb(obj, me, XTEST, Default, OXTEST, odefault)
You test the object.
```

::: seealso
- [@verb]
- [TRIGGER()]
- [compatibility config]
:::
# vmin()
<!-- since: 0.9.0 -->
`vmin(<vector1>, <vector2>[, <delimiter>[, <osep>]])`

  Returns a new vector made out of the minimums of each corresponding pair of numbers from the two vectors. The vectors must be of the same length.

  > think vmin(1 2 3, 4 1 2)<br>
  1 1 2


::: seealso
- [Vector functions]
:::
# vmax()
<!-- since: 0.9.0 -->
`vmax(<vector1>, <vector2>[, <delimiter>[, <osep>]])`

  Returns a new vector made out of the maximums of each corresponding pair of numbers from the two vectors. The vectors must be of the same length.

  > think vmax(1 2 3, 4 1 2)<br>
  4 2 3


::: seealso
- [Vector functions]
:::
# version()
# numversion()
<!-- since: 0.9.0 -->
`version()`<br>
`numversion()`

  version() returns "PennMUSH emulated in SharpMUSH " followed by the server's version. numversion() returns the same version as one integer, for comparing versions in softcode: the major version, then three digits each for the minor and patch versions, then 000 where PennMUSH puts its patchlevel. Version 2.1.3 is 2001003000. A prerelease such as 2.1.3-rc.1 gives the same number as 2.1.3.

  Example:
```sharp
say version()
You say, "PennMUSH emulated in SharpMUSH 2.0.0"
say numversion()
You say, "2000000000"
```


::: seealso
- [@version]
:::
# visible()
<!-- since: 0.9.0 -->
`visible(<object>, <victim>[/<attribute>])`

  If no attribute name is provided, this function returns 1 if `<object>` can examine `<victim>` (see [examine]), or 0, if it cannot. If an attribute name is given, the function returns 1 if `<object>` can see the attribute `<attribute>` on `<victim>`, or 0, if it cannot.

  If `<attribute>` does not exist, the function returns 0. If `<object>` or `<victim>` cannot be found, it returns a #-1 error.


::: seealso
- [CONTROLS()]
- [VISUAL]
- [HASATTRPVAL()]
- [XGET()]
:::
# vmag()
<!-- since: 0.9.0 -->
`vmag(<vector>[, <delimiter>])`

  Returns the magnitude of a vector, using a Euclidean distance metric. That is, for vector a b c d, returns sqrt(a^2+b^2+c^2+d^2).

  > think vmag(3 4)<br>
  5


::: seealso
- [Vector functions]
:::
# vmul()
<!-- since: 0.9.0 -->
`vmul(<vector1|number1>, <vector2|number2>[, <delimiter>[, <osep>]])`

  Returns the result of either multiplying a vector by a number, or the element-wise product of two vectors. The element-wise product of a b c by w x z is aw bx cz

  > think vmul(1 2 3, 2)<br>
  2 4 6<br>
  > think vmul(1 2 3, 2 3 4)<br>
  2 6 12


::: seealso
- [Vector functions]
:::
# vsub()
<!-- since: 0.9.0 -->
`vsub(<vector1>, <vector2>[, <delimiter>[, <osep>]])`

  Returns the difference between two vectors.

  > think vsub(3 4 5, 3 2 1)<br>
  0 2 4


::: seealso
- [Vector functions]
- [SUB()]
:::
# vunit()
<!-- since: 0.9.0 -->
`vunit(<vector>[, <delimiter>])`

  Returns the unit vector (a vector of magnitude 1), which points in the same direction as the given vector.

  > think vunit(2 0 0)<br>
  1 0 0<br>
  > think vmul(vunit(5 6 7), vmag(5 6 7))<br>
  5 6 7


::: seealso
- [Vector functions]
:::
# width()
# height()
# SCREENWIDTH
# SCREENHEIGHT
<!-- since: 0.9.0 -->
`width(<player|descriptor>[, <default>])`<br>
`height(<player|descriptor>[, <default>])`

  These two functions return the screen width and height for a connected player. If the player's client is capable of doing so, it will let the mush know what the correct sizes are on connection and when the client is resized.

  The defaults are 78 for width, and 24 for height, the normal minimal values. These can be overridden when calling the function by providing the default to the function. Players can change the value that will be returned when the functions are called on them with the special SCREENWIDTH and SCREENHEIGHT commands, both of which take a number as their sole argument, and set the appropriate field.

  When used on something that's not a visible player, the functions return the default values.

  The intent of these functions is allow softcode that does formatting to be able to produce a display that can make full use of any given screen size.
# where()
<!-- since: 0.9.0 -->
`where(<object>)`

  This function returns the "true" location of an object. This is the standard location (i.e. where the object is) for things and players, the source room for exits, and #-1 for rooms.

  In other words, the "true" location of an object is where it is linked into the database. For example, an exit appears in the room of its "home", not its "location" (the LOC() function on an exit<br>
  will return the latter). A room's "real" location is always Nothing (the LOC() function will return its drop-to).


::: seealso
- [ROOM()]
- [LOC()]
- [RNUM()]
- [locate()]
- [HOME()]
- [@whereis]
- [RLOC()]
:::
# wipe()
<!-- since: 0.9.0 -->
`wipe(<object>[/<attribute pattern>])`

  This function is equivalent to @wipe, and attempts to wipe all the attributes on `<object>` whose names match `<attribute pattern>`, or "**" (every attribute, including those inside attribute trees) if no pattern is given. It returns nothing. Like @wipe, this function will destroy entire attribute trees; to safely remove a single attribute, use attrib_set() instead.

  If you do not control `<object>`, it tells you why, as @wipe does, and returns `#-1 PERMISSION DENIED: NOT CONTROLLED`.


::: seealso
- [@wipe]
- [ATTRIB_SET()]
- [SET()]
- [SETTING-ATTRIBUTES]
:::
# wordpos()
<!-- since: 0.9.0 -->
`wordpos(<list>, <number>[, <delimiter>])`

  Returns the number of the word within `<list>` where the `<number>`th character falls. Characters and words are numbered starting with 1, and `<delimiter>`s between words are treated as belonging to the word that follows them. If the list is less than `<number>` characters long, #-1 is returned. `<delimiter>` defaults to a space.

  Example:
```sharp
say wordpos(foo bar baz, 5)
You say, "2"
```


::: seealso
- [MEMBER()]
- [POS()]
- [LPOS()]
:::
# words()
<!-- since: 0.9.0 -->
`words(<list>[, <delimiter>])`

  words() returns the number of elements in `<list>`. Elements of `<list>` are separated by `<delimiter>`, which defaults to a space.

  When the `<delimiter>` is a space, empty elements are not counted.

  Examples:
```sharp
think words(1 2%b%b3, %b)
3
```

    > think words(1|2||3, |)<br>
    4


::: seealso
- [STRLEN()]
- [ITEMS()]
:::
# xattr()
# xattrp()
# regxattr()
# regxattrp()
<!-- since: 0.9.0 -->
`xattr(<object>[/<attribute pattern>], <start>, <count>[, <osep>])`<br>
`xattrp(<object>[/<attribute pattern>], <start>, <count>[, <osep>])`<br>
`regxattr(<object>[/<regexp>], <start>, <count>[, <osep>])`<br>
`regxattrp(<object>[/<regexp>], <start>, <count>[, <osep>])`

  xattr() fetches `<count>` or fewer attribute names from `<object>` starting at position `<start>`. It is useful when the number of attributes on an object causes lattr() to exceed the buffer limit. The resulting list is separated by `<osep>`, which defaults to a space. `<start>` begins at 1.

  It is equivalent to<br>
`extract(lattr(<object>[/<attribute pattern>]), <start>, <count>, <osep>)`

  `<attribute pattern>` is a wildcard pattern which defaults to "*"; use "**" to get all attributes, including leaf attributes in trees. regxattr() matches attributes against the regular expression `<regexp>`.

  xattrp() and regxattrp() will include attributes from parents. Do note that parent attributes are listed _after_ child attributes, not sorted alphabetically.


::: seealso
- [NATTR()]
- [LATTR()]
- [WILDCARDS]
- [regexp]
:::
# xor()
<!-- since: 0.9.0 -->
`xor(<boolean1>[, <boolean2>, ... , <booleanN>])`

  Takes one or more booleans and returns a 1 if one, and only one, of the inputs is equivalent to true(1).

  With the `mux_logic` @config option on, xor() is TinyMUX's and RhostMUSH's: each argument is tested by its leading signed integer, and the answer is 1 when an odd number of them are true, so `xor(1,1,1)` is 1. See [compatibility config].


::: seealso
- [boolean values]
- [AND()]
- [OR()]
- [NOT()]
- [NOR()]
- [LMATH()]
- [CAND()]
- [land()]
- [NCOR()]
:::
# xvcon()
# xcon()
<!-- since: 0.9.0 -->
`xcon(<object>, <start>, <count>)`<br>
`xvcon(<object>, <start>, <count>)`

  xcon() fetches `<count>` or fewer item dbrefs from `<object>`'s contents starting at position `<start>`. It is useful when the number of objects in a container causes lcon() to exceed the buffer limit.

  It is equivalent to extract(lcon(`<object>`), `<start>`, `<count>`)

  xvcon() is identical, but follows the restrictions of lvcon().


::: seealso
- [NVCON()]
- [LCON()]
- [LVCON()]
:::
# xvexits()
# xexits()
<!-- since: 0.9.0 -->
`xexits(<room>, <start>, <count>)`<br>
`xvexits(<room>, <start>, <count>)`

  xexits() fetches `<count>` or fewer exit dbrefs from `<room>` starting at position `<start>`. It is useful when the number of exits in a container causes lexits() to exceed the buffer limit.

  It is equivalent to extract(lexits(`<room>`), `<start>`, `<count>`)

  xvexits() is identical, but follows the restrictions of lvexits().


::: seealso
- [NVEXITS()]
- [LEXITS()]
- [LVEXITS()]
:::
# xvplayers()
# xplayers()
<!-- since: 0.9.0 -->
`xplayers(<object>, <start>, <count>)`<br>
`xvplayers(<object>, <start>, <count>)`

  xplayers() fetches `<count>` or fewer player dbrefs from `<object>`'s contents starting at position `<start>`. It is useful when the number of players in a container causes lplayers() to exceed the buffer limit. It is equivalent to

`extract(lplayers(<object>), <start>, <count>)`

  xvplayers() is identical, but follows the restrictions of lvplayers().


::: seealso
- [NVPLAYERS()]
- [LPLAYERS()]
- [LVPLAYERS()]
- [XVTHINGS()]
- [XVEXITS()]
:::
# xvthings()
# xthings()
# xobjects()
# xvobjects()
<!-- since: 0.9.0 -->
`xthings(<object>, <start>, <count>)`<br>
`xvthings(<object>, <start>, <count>)`

  xthings() fetches `<count>` or fewer non-player dbrefs from `<object>`'s contents starting at position `<start>`. It is useful when the number of things in a container causes lthings() to exceed the buffer limit. It is equivalent to:

`extract(lthings(<object>), <start>, <count>)`

  xvthings() is identical, except it follows the restrictions of lvthings().


::: seealso
- [NVTHINGS()]
- [LTHINGS()]
- [LVTHINGS()]
- [XVPLAYERS()]
- [XVEXITS()]
:::
# xwho()
# xwhoid()
# xmwho()
# xmwhoid()
<!-- since: 0.9.0 -->
`xwho([<looker>, ]<start>, <count>)`<br>
`xmwho(<start>, <count>)`<br>
`xwhoid([<looker>, ]<start>, <count>)`<br>
`xmwhoid(<start>, <count>)`

  xwho() fetches `<count>` or fewer player dbrefs from the list of connected players, starting at position `<start>`. It is useful when the number of players connected causes lwho() or pemits in +who $-commands to exceed buffer limits. If a `<looker>` is given, only includes players who `<looker>` can see are online. It is equivalent to:

`extract(lwho([<looker>]), <start>, <count>)`

  xmwho() does not include hidden players (like mwho()).

  xwhoid() and xmwhoid() return objids instead of dbrefs.


::: seealso
- [LWHO()]
- [MWHO()]
- [NMWHO()]
- [ZWHO()]
:::
# zfind()
<!-- since: 0.9.0 -->
`zfind(<zone>[, <osep>])`

  Returns the dbrefs of every object @chzone'd to `<zone>` that you may examine, separated by `<osep>` (a space by default).

  You must be See_All or pass `<zone>`'s @lock/zone. Objects you could not examine are left out rather than erroring, so the result is what you may see and not necessarily the whole zone.

  This is a SharpMUSH function; PennMUSH offers the zone lists through [lsearch()] and [ZWHO()].


::: seealso
- [ZWHO()]
- [ZONE()]
- [@chzone]
- [lsearch()]
- [ZCHILDREN()]
:::
# zwho()
# zmwho()
<!-- since: 0.9.0 -->
`zwho(<object>[, <viewer>])`<br>
`zmwho(<object>)`

  These functions return the dbrefs of all currently-connected players in locations @chzone'd to `<object>`. zmwho() does not include hidden players, while zwho() returns all players that the caller can see are online. You must be See_All or pass `<object>`'s @lock/zone to use these functions.

  See_All players can pass a `<viewer>` argument to zwho() to get only those players that `<viewer>` can see is online.


::: seealso
- [LWHO()]
- [NMWHO()]
- [ZONE()]
- [ZFUN()]
- [ZEMIT()]
:::
# zemit()
# nszemit()
<!-- since: 0.9.0 -->
`zemit(<zone>, <message>)`<br>
`nszemit(<zone>, <message>)`

  zemit() emits `<message>` in every room @chzone'd to `<zone>`, as per @zemit.

  nszemit() works like @nszemit.


::: seealso
- [@zemit]
- [ZONE()]
- [ZFUN()]
- [ZWHO()]
- [zones]
:::
# zfun()
<!-- since: 0.9.0 -->
`zfun(<attribute>[, <arg0>[, <arg1>[, ... , <arg29>]]])`<br>
`zfun(<zone>/<attribute>[, <arg0>[, <arg1>[, ... , <arg29>]]])`

  This function evaluates an attribute on the caller's Zone object. It is essentially identical to

`ufun(zone(me)/<attribute>[, <arg0>[, ... , <arg29>]])`

  An object in several zones can name the one: `<zone>/<attribute>` is that zone's attribute, and a zone the caller is not in gives `#-1 INVALID ZONE`. See [ZFUN2()] for the rest of the family.


::: seealso
- [u()]
- [GET()]
- [ZONE()]
- [ZEMIT()]
- [ZWHO()]
- [ZFUN2()]
- [zones]
- [NSZEMIT()]
- [pfun()]
- [ZMWHO()]
:::
# zone()
<!-- since: 0.9.0 -->
`zone(<object>[, <new zone>])`

  Returns `<object>`'s zone, or #-1 if it has no zone. You must be able to examine the object; if you can't, zone() returns #-1.

  If a `<new zone>` is given, zone() attempts to change the zone of `<object>` to `<new zone>` first - see help @chzone for details.


::: seealso
- [@chzone]
- [ZFUN()]
- [ZWHO()]
- [zemit()]
- [ZONES]
- [LZONE()]
:::
# uptime()
<!-- since: 0.9.0 -->
`UPTIME([<type>[, <precision>]])`

  This function returns the time, as a number of seconds, that something happend (or will happen). Exactly what is returned depends on the given `<type>`, which should be one of:

    upsince   - The time the MUSH was started. This is the default.<br>
    reboot    - The time the MUSH was last rebooted.<br>
    save      - Always -1: SharpMUSH has no scheduled save.<br>
    nextsave  - Always -1.<br>
    dbck      - Always -1: SharpMUSH has no scheduled dbck.<br>
    purge     - The time of the next automatic purge.<br>
    warnings  - The time of the next automatic warnings check, or -1 if automated warnings are disabled.


::: seealso
- [@uptime]
- [SECS()]
- [CONVSECS()]
- [time()]
- [STARTTIME()]
- [RESTARTS()]
- [@dbck]
- [@purge]
- [@warnings]
- [@config]
- [@dump]
- [@shutdown]
:::
# suggest()
<!-- since: 0.9.0 -->
`SUGGEST(<category>, <word>[, <seperator>[, <limit>]])`

  Returns a list of suggested alternatives to `<word>` from vocabulary words known in the given `<category>`. `<seperator>` defaults to space. `<limit>` controls how many suggestions are returned, and defaults to 20.

 This is the same mechanism used to suggest help entries, function names, etc. when an unknown one is encountered.

 Categories and their words are added with @suggest. If the dict_file @config option is set, the server loads that file into the 'words' category at startup, one word per line.

 Example:
```sharp
think suggest(words, ardvark)
AARDVARK AARDVARKS AARDVARK'S etc...
```


::: seealso
- [@SUGGEST]
- [STRDISTANCE()]
:::
# connrecord()
<!-- since: 0.9.0 -->
`CONNRECORD(<id>[, <osep>])`

  This Wizard-only function returns information about a connection if enhanced logging is enabled.

  `<id>` is a value returned by connlog(). connrecord() returns the following fields: DBREF NAME IPADDR HOSTNAME CONNECTION-TIME DISCONNECTION-TIME DISCONNECTION-REASON SSL WEBSOCKET. If the optional `<osep>` argument is given, it is used instead of space to seperate fields.

  If a single connection had multiple logins and logouts, only the last one is used. The NAME field is always "Unknown". If a connection was never logged in, the DBREF field is #-1. If the connection is still active, the DISCONNECTION-TIME is 0 and DISCONNECTION-REASON is empty.

  Times are in seconds since the epoch, as returned by secs().

  This function must be enabled (by the use_connlog @config option); if disabled, it returns #-1.


::: seealso
- [connlog()]
- [ADDRLOG()]
:::
# addrlog()
<!-- since: 0.9.0 -->
`ADDRLOG([<count>, ]ip|hostname, <pattern>[, <osep>])`

  Searches the log of unique sites that have connected to the mush and returns a list of 'IPADDRESS HOSTNAME' pairs that match the given field with the given wildcard pattern, separated by `<osep>`, which defaults to |. If 'count' is given, returns the total number of matches instead.

  Restricted to See_all, Wizard, and Royalty objects.

  This function must be enabled (by the use_connlog @config option); if disabled, it returns #-1.


::: seealso
- [connlog()]
- [CONNRECORD()]
:::
# urlencode()
<!-- since: 0.9.0 -->
`URLENCODE(<string>)`

  This function converts its argument to a URL-encoded string where everything but a-z, A-Z, 0-9, -, ., _, and ~ are converted into %NN where NN is a hex code for their character value.


::: seealso
- [URLDECODE()]
- [@HTTP]
- [http]
- [URL_UNESCAPE()]
:::
# urldecode()
<!-- since: 0.9.0 -->
`URLDECODE(<string>)`

  This function takes a URL-encoded string and returns it in its decoded form. Unprintable characters are converted to question marks.


::: seealso
- [URLENCODE()]
- [@HTTP]
- [http]
- [URL_UNESCAPE()]
:::
# hmac()
<!-- since: 0.9.0 -->
`HMAC(<digest>, <key>, <text>[, <encoding>])`<br>
`HMAC(<text>, <key>[, <digest>])`

  Computes the HMAC (message authentication code) hash for `<text>` using the passphrase `<key>` and the given hash function `<digest>`, which can be any supported by digest(). `<encoding>` can be base16 (The default) or base64.

  The second form is TinyMUX's: `<digest>` defaults to sha256 and the answer is upper-case hexadecimal. Two arguments always mean it; three mean it with the `mux_arguments` @config option on, as after a TinyMUX import.

  Example:
```sharp
think hmac(sha256, secret, this is some text)
9598fd959633f2a64a7d7e985966774aa6f334bc802e5b3301772ec8ed6eed5a
think hmac(sha256, secret, this is some text, base64)
lZj9lZYz8qZKfX6YWWZ3SqbzNLyALlszAXcuyO1u7Vo=
```


::: seealso
- [DIGEST()]
- [Hash]
:::
