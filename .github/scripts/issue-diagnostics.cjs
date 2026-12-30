'use strict';

const marker = '<!-- diagnostics-request -->';

function hasDiagnostics(text) {
  // Only identify attachments. Never download or execute issue content.
  return /https:\/\/github\.com\/(?:user-attachments\/files\/\d+|[^/\s]+\/[^/\s]+\/files\/\d+)\/[^\s<>)]*\.zip(?:[?#][^\s<>)]*)?(?=$|[\s<>)])/im.test(text || '');
}

module.exports = async ({ github, context }) => {
  const { owner, repo } = context.repo;
  const issue_number = context.issue.number;
  const { data: issue } = await github.rest.issues.get({ owner, repo, issue_number });
  if (issue.pull_request || issue.state !== 'open' || !issue.labels.some(l => l.name === 'bug')) return;
  const comments = await github.paginate(github.rest.issues.listComments, { owner, repo, issue_number, per_page: 100 });
  const received = hasDiagnostics(issue.body) || comments.some(c => c.user?.type !== 'Bot' && hasDiagnostics(c.body));
  const label = 'needs-diagnostics';
  const tagged = issue.labels.some(l => l.name === label);
  if (received) {
    if (tagged) await github.rest.issues.removeLabel({ owner, repo, issue_number, name: label }).catch(e => { if (e.status !== 404) throw e; });
    return;
  }
  if (!tagged) {
    try { await github.rest.issues.getLabel({ owner, repo, name: label }); }
    catch (e) {
      if (e.status !== 404) throw e;
      await github.rest.issues.createLabel({ owner, repo, name: label, color: 'FBCA04', description: 'Awaiting reviewed diagnostics or an export-failure explanation' })
        .catch(e => { if (e.status !== 422) throw e; });
    }
    await github.rest.issues.addLabels({ owner, repo, issue_number, labels: [label] });
  }
  if (!comments.some(c => c.user?.type === 'Bot' && c.body?.includes(marker)))
    await github.rest.issues.createComment({ owner, repo, issue_number, body: `${marker}\nPlease attach a reviewed ZIP from **Logging → Export diagnostics** (called **Export Support Bundle** in older versions). Never attach the original config.json or signing keys. If startup or export fails, explain what happens; the report will remain open for investigation.` });
};
module.exports.hasDiagnostics = hasDiagnostics;
