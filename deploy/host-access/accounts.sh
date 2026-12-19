#!/bin/bash
# Only the service identity may invoke the validated helper. No PTY or shell.
create_units_account() {
  useradd --system --no-create-home --home-dir "$unit_home" --shell /bin/sh --user-group corvus-units
  created_units=yes
  install -d -m755 "$unit_home" "$unit_home/.ssh"
  ssh-keygen -q -t ed25519 -N '' -f "$p/units" -C corvus-units
  printf 'from="%s",restrict,command="/usr/bin/sudo -n /usr/local/sbin/corvus-units" %s\n' "$client" "$(cat "$p/units.pub")" > "$unit_home/.ssh/authorized_keys"
  chmod 644 "$unit_home/.ssh/authorized_keys"
  printf 'corvus-units ALL=(root) NOPASSWD: /usr/local/sbin/corvus-units ""\n' > "$base/rule.new"
  visudo -cf "$base/rule.new"
  mv "$base/rule.new" "$base/rule"
  install -m440 "$base/rule" "$rule.new"
  mv "$rule.new" "$rule"
}
