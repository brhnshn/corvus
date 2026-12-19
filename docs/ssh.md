# SSH

[Optional Linux setup / İsteğe bağlı Linux kurulumu](host-access.md) · Separate SSH identities for interactive sessions and systemd. Terminal ve systemd için farklı SSH hesapları kullanılır.

## Türkçe

Özellik varsayılan olarak kapalıdır. HTTPS, Hub kimlik doğrulaması ve yönetici oturumu kullanın. Hub işleminin erişebileceği, yalnızca yöneticinin yazabildiği, dosya yöneticisinin ve yedeklerin dışında kalan özel bir dizini salt okunur bağlayın. Mutlak konumu CORVUS_SSH_DIRECTORY ile ayarlayın. Docker Hub imajında OpenSSH istemcisi vardır. Yerel derlemede /usr/bin/ssh gerekir.

Her sistem kimliği için bir alt dizin kullanın. Yerel makine kimliği local-host. İçinde üç dosya olmalı.

- target.json örneği `{"host":"server.example","port":22,"user":"operator"}`
- key, yalnızca işlem sahibinin okuyabildiği SSH özel anahtarı. Anahtarın kullanıcı hesabını gerekli işlemlerle sınırlayın.
- known_hosts, sunucu kimliğini ayrı bir kanaldan doğruladıktan sonra yazılan `corvus-<sistem-kimliği> <algoritma> <açık-anahtar>` kaydı.

SSH doğrudan Hub'dan çıkar ve ajanın tünelini kullanmaz. Tarayıcı sunucu adresi veya anahtar göndermez. En fazla bir oturum aynı hedefe bağlanabilir. Oturum süresi 30 dakikadır. Terminal sekmesi gizlenince bağlantı kapanır. Tarayıcı boyutu değişince görünüm yeniden hesaplanır, uzaktaki PTY otomatik yeniden boyutlandırılmaz. SSH bağlantısını kapatmak arka plan görevlerinin sona erdiğini garanti etmez.

## English

Disabled by default. Use HTTPS and a signed-in Hub administrator. Mount a trusted read-only directory outside backup and file manager roots. Set CORVUS_SSH_DIRECTORY to its absolute path. Native Hub installations need /usr/bin/ssh. For each system ID, including local-host, supply target.json as above, an owner-only key file named key and an independently verified known_hosts entry with the alias corvus-<system-id>. Use a dedicated limited account. No browser-supplied destination, shell command or password is accepted. The Hub connects directly to the host over SSH. One session per target, 30 minutes maximum. Hiding the tab disconnects the browser. Remote PTY sizes do not follow browser resizes. Background processes may survive disconnects.
