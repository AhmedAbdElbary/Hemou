import { test, expect } from '@playwright/test';
import { setupMockOidc, signInWithMockOidc } from './oidc-auth.fixture';

// US-5 smoke test: Engineer drafts change request for SP-200 section 4.2 ->
// Approver Edit & Approve -> re-confirms diff -> Executed reflected live in Engineer's view.
test('US-5: Engineer drafts CR, Approver edits & confirms, live SSE updates Engineer card', async ({ browser }) => {
  const approvalId = '11111111-1111-1111-1111-111111111111';
  const workflowRunId = '22222222-2222-2222-2222-222222222222';

  let currentStatus = 'Pending';
  let currentAfterJson = JSON.stringify({
    assetTag: 'P-101',
    title: 'SP-200 section 4.2',
    summary: 'Upgrade impeller per SP-200 section 4.2',
    status: 'PendingApproval',
  });
  let currentFinalArgs = JSON.stringify({
    assetTag: 'P-101',
    title: 'SP-200 section 4.2',
    summary: 'Upgrade impeller per SP-200 section 4.2',
  });

  const makeDetail = () => ({
    id: approvalId,
    workflowRunId,
    toolName: 'create_change_request',
    targetResource: 'P-101',
    targetVersionETag: null,
    beforeStateJson: '{}',
    afterStateJson: currentAfterJson,
    finalValidatedArgsJson: currentFinalArgs,
    editedArgsJson: currentStatus === 'Pending' ? null : currentFinalArgs,
    involvedDocumentIds: [],
    status: currentStatus,
    requesterPrincipal: 'user:engineer',
    approverPrincipal: currentStatus === 'Executed' ? 'user:approver' : null,
    executorPrincipal: currentStatus === 'Executed' ? 'user:approver' : null,
    idempotencyKey: 'idem-us5-1',
    payloadHash: 'a'.repeat(64),
    executionIntentRecordedAtUtc: null,
    expiresAtUtc: new Date(Date.now() + 3600_000).toISOString(),
    createdAtUtc: new Date().toISOString(),
    decidedAtUtc: null,
    executedAtUtc: currentStatus === 'Executed' ? new Date().toISOString() : null,
    decisionNote: null,
    rowVersion: currentStatus === 'Pending' ? 1 : currentStatus === 'ReconfirmationRequired' ? 2 : 3,
    separationOfDutiesEnforced: true,
  });

  const engineerContext = await browser.newContext();
  const engineerPage = await engineerContext.newPage();
  await setupMockOidc(engineerPage, ['Engineer'], 'engineer');

  await engineerPage.route('**/api/chat/conversations', async (route) => {
    await route.fulfill({ status: 200, contentType: 'application/json', body: '[]' });
  });

  await engineerPage.route('**/api/chat/stream', async (route) => {
    const sse = [
      `event: tool_call\ndata: ${JSON.stringify({
        type: 'tool_call',
        modelId: 'llama3.2:3b',
        conversationId: '33333333-3333-3333-3333-333333333333',
        toolCall: {
          toolName: 'create_change_request',
          summary: `Submitted write tool 'create_change_request' for human approval (${approvalId}).`,
          status: 'awaiting_approval',
        },
      })}\n\n`,
      `event: approval_required\ndata: ${JSON.stringify({
        type: 'approval_required',
        modelId: 'llama3.2:3b',
        conversationId: '33333333-3333-3333-3333-333333333333',
        approvalRequired: {
          approvalId,
          workflowRunId,
          toolName: 'create_change_request',
          targetResource: 'P-101',
          targetVersionETag: null,
          beforeStateJson: '{}',
          afterStateJson: currentAfterJson,
          expiresAtUtc: new Date(Date.now() + 3600_000).toISOString(),
          status: 'Pending',
        },
      })}\n\n`,
      `event: delta\ndata: ${JSON.stringify({
        type: 'delta',
        content: 'Change request drafted for SP-200 section 4.2 and awaiting approval.',
        modelId: 'llama3.2:3b',
        conversationId: '33333333-3333-3333-3333-333333333333',
      })}\n\n`,
      `event: done\ndata: ${JSON.stringify({
        type: 'done',
        modelId: 'llama3.2:3b',
        conversationId: '33333333-3333-3333-3333-333333333333',
      })}\n\n`,
    ].join('');

    await route.fulfill({
      status: 200,
      contentType: 'text/event-stream',
      body: sse,
    });
  });

  await engineerPage.route(`**/api/approvals/${approvalId}`, async (route) => {
    await route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(makeDetail()) });
  });

  let streamPollCount = 0;
  await engineerPage.route('**/api/approvals/stream', async (route) => {
    streamPollCount++;
    if (currentStatus === 'Executed') {
      const evt = {
        eventId: `${approvalId}:3:${Date.now()}`,
        approvalId,
        workflowRunId,
        toolName: 'create_change_request',
        targetResource: 'P-101',
        status: 'Executed',
        requesterPrincipal: 'user:engineer',
        involvedDocumentIds: [],
        occurredAtUtc: new Date().toISOString(),
      };
      await route.fulfill({
        status: 200,
        contentType: 'text/event-stream',
        body: `: connected\n\nid: ${evt.eventId}\nevent: approval_status_changed\ndata: ${JSON.stringify(evt)}\n\n`,
      });
    } else {
      await route.fulfill({
        status: 200,
        contentType: 'text/event-stream',
        body: `: connected ${streamPollCount}\n\n`,
      });
    }
  });

  await signInWithMockOidc(engineerPage, 'engineer');
  await engineerPage.getByLabel('Message').fill('Raise a change request for spec SP-200 section 4.2');
  await engineerPage.getByRole('button', { name: 'Send' }).click();

  const engineerCard = engineerPage.locator(`[data-approval-id="${approvalId}"]`);
  await expect(engineerCard).toBeVisible();
  await expect(engineerCard).toContainText('Pending');
  await expect(engineerCard.getByRole('button', { name: 'Approve' })).toHaveCount(0);

  // Approver signs in in second browser context
  const approverContext = await browser.newContext();
  const approverPage = await approverContext.newPage();
  await setupMockOidc(approverPage, ['Approver'], 'approver');

  await approverPage.route('**/api/chat/conversations', async (route) => {
    await route.fulfill({ status: 200, contentType: 'application/json', body: '[]' });
  });
  await approverPage.route('**/api/approvals/stream', async (route) => {
    await route.fulfill({ status: 200, contentType: 'text/event-stream', body: ': connected\n\n' });
  });
  await approverPage.route('**/api/approvals', async (route) => {
    await route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify([makeDetail()]) });
  });
  await approverPage.route(`**/api/approvals/${approvalId}`, async (route) => {
    await route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(makeDetail()) });
  });
  await approverPage.route(`**/api/approvals/${approvalId}/decision`, async (route) => {
    const body = route.request().postDataJSON() as { action: number; editedArgsJson?: string | null };
    if (body.action === 1) {
      currentStatus = 'ReconfirmationRequired';
      currentFinalArgs = body.editedArgsJson || currentFinalArgs;
      currentAfterJson = JSON.stringify({
        assetTag: 'P-101',
        title: 'SP-200 section 4.2 (Verified)',
        summary: 'Upgrade impeller per SP-200 section 4.2',
        status: 'PendingApproval',
      });
      await route.fulfill({
        status: 200,
        contentType: 'application/json',
        body: JSON.stringify({
          approval: makeDetail(),
          reconfirmationRequired: true,
          reauthorizationRequired: false,
        }),
      });
    } else if (body.action === 2) {
      currentStatus = 'Executed';
      await route.fulfill({
        status: 200,
        contentType: 'application/json',
        body: JSON.stringify({
          approval: makeDetail(),
          executionResponseJson: JSON.stringify({ id: 'CR-503', assetTag: 'P-101', status: 'PendingApproval' }),
          reconfirmationRequired: false,
          reauthorizationRequired: false,
        }),
      });
    }
  });

  await signInWithMockOidc(approverPage, 'approver');
  await approverPage.getByRole('button', { name: 'More', exact: true }).click();
  await approverPage.locator('nav a[href="/approvals"]').click();

  const approverCard = approverPage.locator(`[data-approval-id="${approvalId}"]`);
  await expect(approverCard).toBeVisible();
  await approverCard.getByRole('button', { name: 'Edit & Approve' }).click();
  await approverCard.locator('textarea').fill(
    JSON.stringify({
      assetTag: 'P-101',
      title: 'SP-200 section 4.2 (Verified)',
      summary: 'Upgrade impeller per SP-200 section 4.2',
    }),
  );
  await approverCard.getByRole('button', { name: 'Save edit & review diff' }).click();

  await expect(approverCard).toContainText('ReconfirmationRequired');
  await approverCard.getByRole('button', { name: 'Confirm' }).click();
  await approverPage.getByRole('tab', { name: /History/ }).click();
  await expect(approverCard).toContainText('Executed');

  // Engineer's live SSE updates the inline card to Executed without reload
  await expect(engineerCard).toContainText('Executed', { timeout: 10000 });

  await approverContext.close();
  await engineerContext.close();
});
