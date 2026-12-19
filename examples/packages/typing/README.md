![Typing indicators logo](logo.webp)

# Typing indicators

Shows who in the room is typing. A client says over GMCP (`Client.Typing`) when its player starts and stops
typing, and each player in the room who can see them is sent `Client.Typing.Local`, so their client can show
who is typing. Each player chooses whether to send and whether to see it.

## Add-ons

- `typing-config`
- `typing-help`
- `typing-scene`
