"""Owner-only setup. Test real launch URLs and local denial paths without following redirects."""
from pathlib import Path
import tempfile
from urllib.parse import urlsplit, parse_qs
from fixture import App

with tempfile.TemporaryDirectory() as root:
    with App(root) as app:
        app.switch('case@example.org')
        catalog = app.call('get_providers')
        kinds = [(spec['id'],spec['kind']) for spec in catalog['providers']]
        assert ('gmail','sender') in kinds and ('gmail','reader') in kinds
        assert ('smtp','reader') not in kinds and ('imap','sender') not in kinds
        app.call('gmail_start',403,clientId='example')
        app.call('gmail_start',409,clientId='example',consent=True,send=True)
        for op,host,route,data in [('gmail_start','accounts.google.com','/auth/gmail',
                                   {'clientId':'example','clientSecret':'fixture-secret','consent':True}),
                                  ('chatgpt_start','auth.openai.com','/auth/callback',{})]:
            url=app.call(op,**data)['url']
            assert 'fixture-secret' not in url and 'code_verifier' not in url
            parts=urlsplit(url)
            assert parts.hostname == host and parts.scheme=='https'
            fields=parse_qs(parts.query)
            assert fields['code_challenge_method']==['S256'] and fields['state']
            assert fields['redirect_uri']==[app.url+route]
            if op=='gmail_start':
                assert fields['scope']==['https://www.googleapis.com/auth/gmail.readonly']
        app.call('configure_ai',409,ai='chatgpt',model='example',consent=True)
        app.call('configure_ai',403,ai='openai',model='example',apiKey='for-tests-only')
        app.call('configure_ai',ai='openai',model='example',apiKey='for-tests-only',consent=True)
        assert not app.call('get_status')['enabled']
        assert app.call('get_providers')['ai']=='openai'
        assert 'for-tests-only' not in str(app.call('get_providers')) + str(app.call('get_activity'))
        grant=app.call('create_grant',name='External',scopes=['read','configure','draft','send'])
        for op in ['gmail_start','chatgpt_start','configure_ai','test_ai','get_providers','configure_agent']:
            app.post('/agent/action',{'operation':op},403,Authorization='Bearer '+grant['token'])
        app.call('configure_mail',reader='none',sender='none')
        app.post('/agent/action',{'operation':'get_status'},401,Authorization='Bearer '+grant['token'])
        app.switch('another@example.org')
        assert app.call('get_providers')['ai']=='off'
    for item in (Path(root)/'DispatchMailboxV1').glob('*.sqlite*'):
        assert b'for-tests-only' not in item.read_bytes()
print('PASS owner setup, OAuth scope choices, consent, credential isolation and grant rotation')
