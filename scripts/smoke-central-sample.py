"""Run the real local API + X/Y consumers through authenticated HTTP, without a browser."""
import argparse
import html
import http.cookiejar
import json
import os
from pathlib import Path
import re
import subprocess
import tempfile
import time
import urllib.error
import urllib.request

parser = argparse.ArgumentParser()
parser.add_argument('--dotnet', default='dotnet')
args = parser.parse_args()
root = Path(__file__).resolve().parents[1]
assembly = root / 'dotnet/samples/Survey.SampleHost/bin/Debug/net8.0/Survey.SampleHost.dll'

def request(client, url, data=None, token=None):
    headers = {'Content-Type': 'application/json'}
    if token:
        headers['RequestVerificationToken'] = token
    req = urllib.request.Request(url, data=None if data is None else json.dumps(data).encode(), headers=headers)
    try:
        with client.open(req, timeout=10) as response:
            return response.status, response.read().decode(errors='replace')
    except urllib.error.HTTPError as error:
        return error.code, error.read().decode()

with tempfile.TemporaryFile(mode='w+') as log:
    env = dict(os.environ, ASPNETCORE_ENVIRONMENT='Development')
    process = subprocess.Popen([args.dotnet, str(assembly)], cwd=root, env=env, stdout=log, stderr=subprocess.STDOUT)
    try:
        x = urllib.request.build_opener(urllib.request.HTTPCookieProcessor(http.cookiejar.CookieJar()), urllib.request.ProxyHandler({}))
        y = urllib.request.build_opener(urllib.request.HTTPCookieProcessor(http.cookiejar.CookieJar()), urllib.request.ProxyHandler({}))
        deadline = time.monotonic() + 30
        while True:
            try:
                status, _ = request(x, 'http://127.0.0.1:5091/sample/sign-in')
                if status == 200:
                    break
            except OSError:
                pass
            if process.poll() is not None or time.monotonic() >= deadline:
                log.seek(0)
                raise RuntimeError('Sample startup failed:\n' + log.read()[-5000:])
            time.sleep(.2)
        assert request(y, 'http://127.0.0.1:5092/sample/sign-in')[0] == 200
        _, data = request(x, 'http://127.0.0.1:5091/sample/info')
        survey_id = json.loads(data)['surveyId']
        status, page = request(x, f'http://127.0.0.1:5091/survey-builder/edit/{survey_id}')
        assert status == 200
        token = html.unescape(re.search(r'id="csrf" type="hidden" value="([^"]+)"', page)[1])
        state = json.loads(html.unescape(re.search(r'<textarea id="initial" hidden>(.*?)</textarea>', page, re.S)[1]))
        for name in ['bootstrap.min.css', 'bootstrap-icons.min.css', 'fonts/bootstrap-icons.woff2', 'formio.full.min.js', 'contract.js']:
            assert request(x, f'http://127.0.0.1:5091/_content/SurveyBuilder.Mvc/{name}')[0] == 200
        # Exercise the real MVC save endpoint, not just fixture creation.
        status, created = request(x, 'http://127.0.0.1:5091/survey-builder/save', {
            'id': None, 'versionId': '00000000-0000-0000-0000-000000000000',
            'revision': '00000000-0000-0000-0000-000000000000',
            'title': 'MVC-created survey', 'schema': state['versions'][-1]['schema']}, token)
        assert status == 200
        state = json.loads(created)
        survey_id = state['id']
        version_id = state['versions'][-1]['id']
        status, data = request(x, 'http://127.0.0.1:5091/survey-builder/publish', {'id': survey_id, 'versionId': version_id, 'revision': state['revision']}, token)
        assert status == 200, (status, data[:200])
        status, data = request(x, f'http://127.0.0.1:5091/sample/api/surveys/{survey_id}')
        assert status == 200
        assert json.loads(data)['id'] == version_id
        answers = {'service': {'selection': 'yes', 'comment': 'Good'}, 'features': {'selection': {'speed': True}, 'comment': ''}}
        url = f'http://127.0.0.1:5091/sample/api/surveys/{survey_id}/versions/{version_id}/responses'
        assert request(x, url, answers)[0] == 400
        status, receipt = request(x, url, answers, token)
        assert status == 200
        assert request(x, url, answers, token)[1] == receipt
        assert request(y, f'http://127.0.0.1:5092/sample/api/surveys/{survey_id}')[0] == 404
        assert request(x, f'http://127.0.0.1:5091/respond/{survey_id}')[0] == 200
        print('PASS real JWT API + X/Y hosts: publish, respond, idempotency, antiforgery, isolation and static assets')
    finally:
        process.terminate()
        try:
            process.wait(timeout=10)
        except subprocess.TimeoutExpired:
            process.kill()
            process.wait()
