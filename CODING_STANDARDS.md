# Coding standards

Rules a reviewer applies to a diff. Mechanical rules live in checks instead:
`dotnet format` and the analyzers in CI, and `ReadmeTests` for text the README
quotes from the plugin.

## README follows behaviour

A change a Driver can notice updates the README in the same PR. That covers a
setting's name, default, range or section, when a setting takes effect, what
the tower or the stream shows, a status line, and any step of setup. Read the
README sections that describe the changed behaviour and flag any sentence the
diff makes untrue. The README is for sim racers, so the fix is plain prose
with no technical detail.

`docs/spec.md` follows the same rule for the behaviour it describes.
