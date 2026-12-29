A sign on a room says on the World map what the room offers. It is three attributes on the room:

- ``MAP`MARK``: the words, up to 80 characters.
- ``MAP`MARK`ICON``: a map icon's name, such as `shop`, or a character or two of your own. Without one, the picture of a signpost.
- ``MAP`MARK`TONE``: the sign's colour, one of the colours `tone()` takes (`info`, `green`).

```
&MAP`MARK here=Bakery
&MAP`MARK`ICON here=shop
&MAP`MARK`TONE here=green
```

Output:
```
Quay/MAP`MARK - Set.
Quay/MAP`MARK`ICON - Set.
Quay/MAP`MARK`TONE - Set.
```

A sign needs words or an icon. Clearing both takes it down.

In the portal, choose the room in **Edit map** and open **Sign**.

Packages can put up signs too, up to four on a room. The Scene System puts one on each room where a scene is running, for the players who may see that scene.
