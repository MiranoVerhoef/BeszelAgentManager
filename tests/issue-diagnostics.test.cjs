const { test } = require('node:test');
const assert = require('node:assert/strict');
const { hasDiagnostics } = require('../.github/scripts/issue-diagnostics.cjs');
const requestDiagnostics = require('../.github/scripts/issue-diagnostics.cjs');

test('accepts GitHub ZIP attachments, including older links', () => {
  assert.ok(hasDiagnostics('[bundle.zip](https://github.com/user-attachments/files/123/bundle.zip)'));
  assert.ok(hasDiagnostics('https://github.com/owner/repo/files/123/bundle.ZIP'));
});

function fixture({ body = '', comments = [], labels = [{ name: 'bug' }], state = 'open', pull_request } = {}) {
  const calls = [];
  const record = method => async args => { calls.push([method, args]); return {}; };
  return {
    calls,
    context: { repo: { owner: 'owner', repo: 'repo' }, issue: { number: 81 } },
    github: {
      paginate: async () => comments,
      rest: { issues: {
        get: async () => ({ data: { body, labels, state, pull_request } }),
        listComments: () => {}, getLabel: async () => ({}),
        addLabels: record('label'), removeLabel: record('remove'), createComment: record('comment'),
      } },
    },
  };
}

test('missing diagnostics prompts once and labels without closing', async () => {
  const f = fixture({ body: '$(untrusted input)' });
  await requestDiagnostics(f);
  assert.deepEqual(f.calls.map(c => c[0]), ['label', 'comment']);
  assert.ok(f.calls[1][1].body.includes('Logging'));
  const repeated = fixture({ comments: [{ user: { type: 'Bot' }, body: '<!-- diagnostics-request --> existing' }], labels: [{ name: 'bug' }, { name: 'needs-diagnostics' }] });
  await requestDiagnostics(repeated);
  assert.deepEqual(repeated.calls, []);
});

test('a human follow-up ZIP clears the pending label; bot links do not', async () => {
  const link = 'https://github.com/user-attachments/files/123/diagnostics.zip';
  const f = fixture({ comments: [{ user: { type: 'User' }, body: link }], labels: [{ name: 'bug' }, { name: 'needs-diagnostics' }] });
  await requestDiagnostics(f);
  assert.deepEqual(f.calls.map(c => c[0]), ['remove']);
  const bot = fixture({ comments: [{ user: { type: 'Bot' }, body: link }] });
  await requestDiagnostics(bot);
  assert.deepEqual(bot.calls.map(c => c[0]), ['label', 'comment']);
});

test('does not process pull requests, closed reports or feature/translation requests', async () => {
  for (const options of [{ pull_request: {} }, { state: 'closed' }, { labels: [{ name: 'enhancement' }] }]) {
    const f = fixture(options);
    await requestDiagnostics(f);
    assert.deepEqual(f.calls, []);
  }
});
test('rejects arbitrary hosts and non-ZIP links without interpreting content', () => {
  for (const text of ['https://evil.test/bundle.zip', 'https://github.com/user-attachments/files/123/test.exe', 'https://github.com.evil.test/user-attachments/files/123/test.zip', '$(whoami)', 'diagnostics done'])
    assert.equal(hasDiagnostics(text), false);
});
