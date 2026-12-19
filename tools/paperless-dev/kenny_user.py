"""Create the Paperless user kenny in the development Paperless and print its API token as JSON on stdout.

Development instance only: refuses to run unless PAPERLESS_URL is https://dev.paperless.home.arpa.
Run in /volume1/docker/paperless-dev on the NAS (see docs/design.md, "Development Paperless"):
    sudo docker compose exec -T webserver python3 manage.py shell < ~/kenny-dev/kenny_user.py > ~/kenny-dev/token.json
Safe to repeat: the user, its permissions, the token and the marker field are created only when missing.
The user is neither staff nor superuser and has no password, so it cannot sign in to the web interface.
Permissions follow docs/design.md, "Access": documents view, add and change; correspondents, document types and tags
view and add; custom fields view only (kenny never creates one); notes view and add; its own consumption tasks.
It gets no permissions on existing documents. The marker field (Quelle, text) is created if missing, because
the upload refuses to run without it. Names and counts go to stderr, the token only to stdout.
"""
import json
import sys

from django.conf import settings
from django.contrib.auth.models import Permission, User
from rest_framework.authtoken.models import Token

from documents.models import CustomField

if getattr(settings, "PAPERLESS_URL", "") != "https://dev.paperless.home.arpa":
    raise SystemExit("Not the development instance, stopping")

user, created = User.objects.get_or_create(username="kenny", defaults={"is_staff": False, "is_superuser": False})
if created:
    user.set_unusable_password()
    user.save()
codes = ["view_document", "add_document", "change_document", "view_note", "add_note", "view_customfield", "view_paperlesstask"] + [
    f"{a}_{m}" for m in ("correspondent", "documenttype", "tag") for a in ("view", "add")]
permissions = Permission.objects.filter(content_type__app_label="documents", codename__in=codes)
user.user_permissions.set(permissions)
missing = sorted(set(codes) - set(permissions.values_list("codename", flat=True)))

marker, marker_created = CustomField.objects.get_or_create(name="Quelle", defaults={"data_type": "string"})
token, _ = Token.objects.get_or_create(user=user)
print("User new", created, "| model permissions", user.user_permissions.count(), "of", len(codes),
      "| not found", ", ".join(missing) or "none",
      "| marker field new", marker_created, "type", marker.data_type,
      "| superuser", user.is_superuser, file=sys.stderr)
print(json.dumps({"token": token.key}))
