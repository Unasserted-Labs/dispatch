"""Upgrade isolated legacy research. Optionally initialize with a real PR 3 DLL."""
from contextlib import closing
import os
import sqlite3
from tempfile import TemporaryDirectory
from smoke import App, require


def exercise(app):
    current = app.command
    if os.getenv("DISPATCH_LEGACY_DLL"):
        app.command = ["dotnet", os.environ["DISPATCH_LEGACY_DLL"]]
    app.start()
    w = app.request("POST", "/api/workspaces", {"name": "Upgrade"})[1]["id"]
    contacts = app.action(w, "upsert_contacts", {"items": [
        {"name": f"Creator {i}", "email": f"creator{i}@example.invalid"} for i in range(100)]})
    app.action(w, "create_campaign", {"name": "Research", "instructions": "Original notes",
               "contactIds": [c["id"] for c in contacts]})
    app.action(w, "review_contact", {"id": contacts[-1]["id"], "version": 1, "reviewNote": "Owner review",
                                    "outreachAuthorization": "Declined"})
    before = app.snapshot(w)
    app.stop()
    app.command = current
    path = app.data / "dispatch-v2.db"
    with closing(sqlite3.connect(path)) as db, db:
        db.execute("DELETE FROM __EFMigrationsHistory WHERE MigrationId LIKE '%RepairProposals'")
        for i, c in enumerate(contacts + contacts[:65]):
            db.execute("""INSERT INTO ContactReviewProposals
                (WorkspaceId,Id,Version,ContactId,ContactVersion,Email,AddressStatus,SubmissionPreference,
                SubmissionRestrictions,Evidence,Summary,Status,ProposedBy,ProposedAt)
                VALUES (?, ?, 1, ?, 1, ?, 'Unverified', ?, '', '[]', ?, 'Pending', 'Researcher', '2020-01-01 00:00:00+00:00')""",
                (w, str(i), c["id"], c["email"], "NoPitches" if i == 0 else "Unknown", f"Observation {i}"))
    # A failed backup must leave the repair unapplied.
    folder = app.data / "backups"
    folder.touch()
    try:
        app.start()
    except AssertionError as error:
        require("backups" in str(error), str(error))
    else:
        raise AssertionError("Upgrade continued without a backup")
    finally:
        app.stop()
        folder.unlink()
    app.start()
    backup, = folder.glob("*.db")
    with closing(sqlite3.connect(backup)) as db:
        require(db.execute("PRAGMA integrity_check").fetchone() == ("ok",), "Backup corruption")
        require(db.execute("SELECT count(*) FROM ContactReviewProposals WHERE Status='Pending'").fetchone() == (165,), "Late backup")
    after = app.snapshot(w)
    records = after["contactReviewProposals"]
    pending = [p for p in records if p["status"] == "Pending"]
    require(len(records) == 165 and len(pending) == len({p["contactId"] for p in pending}) == 99, "Repair failed")
    require(after["contacts"][0]["evidenceHold"], "Later positive research erased prohibition")
    require(after["contactReviewHistory"] == before["contactReviewHistory"], "Owner history changed")
    require(after["contacts"][-1]["outreachAuthorization"] == "Declined", "Owner decision changed")
    require(after["campaigns"][0]["contactIds"] == before["campaigns"][0]["contactIds"], "Membership changed")
    require(after["campaigns"][0]["instructions"] == "Original notes", "Notes changed")
    app.stop()
    app.start()
    require(list(folder.glob("*.db")) == [backup] and app.snapshot(w)["contactReviewProposals"] == records, "Repeated repair")


if __name__ == "__main__":
    with TemporaryDirectory() as directory:
        app = App(directory)
        try:
            exercise(app)
            print("PASS: verified backup, failed-backup abort, 165-row repair, owner history and restart")
        finally:
            app.stop()
