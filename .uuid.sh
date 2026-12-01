
#!/bin/bash
chmod a+r /sys/class/dmi/id/product_uuid

echo 'f /sys/class/dmi/id/product_uuid 0644 root root -' > /etc/tmpfiles.d/product_uuid.conf

systemd-tmpfiles --create

echo "Demet hn, çok seviyorum"