`+config census/scope` holds filters every census starts from, written as `+census` takes them.
Empty, the default, counts every character but guests, God and the package manager.

Staff with the softcode.census.staff permission count every character anyway with `+census/all`.

Example:

```
> +config census/scope=role=approved/offline<90d
```

Output: a line from `+config`. From then on `+census` counts only approved characters who were on in
the last 90 days, and its footer says so.
