import tempfile
from pathlib import Path
from fixture import App

with tempfile.TemporaryDirectory() as root:
    legacy = Path(root) / 'dispatch.db'
    legacy.write_bytes(b'old jobs, grants and secrets')
    with App(root, Mail__LiveSendingEnabled='true', Mail__ReceiveEnabled='true') as app:
        app.post('/session', {'token': app.token}, 401)
        status = app.call('get_status')
        assert not status['live'] and not status['enabled'] and status['ai'] == 'off'
        assert not app.call('search_threads')
        item = dict(external='in-1', subject='Question', body='Hello', **{'from': 'alex@example.org'})
        first = app.call('capture_inbound', **item)
        assert app.call('search_threads')[0]['thread'] == first['thread']
        assert not app.call('search_contacts')
        assert legacy.read_bytes() == b'old jobs, grants and secrets'
    with App(root) as app:
        assert not app.call('capture_inbound', **item)['inserted']
        assert len(app.call('get_thread', thread=first['thread'])) == 1
        app.switch('second@example.org')
        assert not app.call('search_threads')
        app.post('/api/action', dict(operation='search_threads', mailboxId=status['mailboxId']), 409)
print('PASS clean cutover, unknown sender, isolation, restart and replay')
