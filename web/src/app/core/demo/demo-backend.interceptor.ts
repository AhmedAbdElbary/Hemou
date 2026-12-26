import { HttpErrorResponse, HttpInterceptorFn, HttpResponse } from '@angular/common/http';
import { inject } from '@angular/core';
import { from, map, of, throwError } from 'rxjs';
import { GraphDirection } from '../graph/graph.models';
import { DEMO_USER } from './demo-data';
import { DemoStateService } from './demo-state.service';

function ok<T>(body: T, status = 200) {
  const cloned =
    body !== null && body !== undefined && !(body instanceof Blob) && !(body instanceof ArrayBuffer)
      ? structuredClone(body)
      : body;
  return of(new HttpResponse({ status, body: cloned }));
}

function problem(
  status: number,
  title: string,
  detail: string,
  url: string,
  extra?: Record<string, unknown>,
) {
  return throwError(
    () =>
      new HttpErrorResponse({
        status,
        statusText: title,
        url,
        error: { title, detail, ...extra },
      }),
  );
}

function notFound(url: string) {
  return problem(404, 'Not Found', `Demo resource not found for ${url}`, url);
}

export const demoBackendInterceptor: HttpInterceptorFn = (req, next) => {
  const urlObj = new URL(req.urlWithParams, 'http://demo.local');
  const path = urlObj.pathname;
  if (!path.startsWith('/api/')) {
    return next(req);
  }

  const state = inject(DemoStateService);
  const method = req.method.toUpperCase();
  const params = urlObj.searchParams;

  // Identity
  if (method === 'GET' && path === '/api/me') {
    return ok({
      subject: DEMO_USER.subject,
      displayName: DEMO_USER.displayName,
      roles: [...DEMO_USER.roles],
      principals: [`user:${DEMO_USER.subject}`, 'group:engineering', ...DEMO_USER.roles.map((r) => `role:${r}`)],
    });
  }

  // Conversations & Feedback
  if (method === 'GET' && path === '/api/chat/conversations') {
    return ok(state.listConversations());
  }
  const convMatch = /^\/api\/chat\/conversations\/([^/]+)$/.exec(path);
  if (convMatch) {
    const id = decodeURIComponent(convMatch[1]);
    if (method === 'GET') {
      const conv = state.getConversation(id);
      return conv ? ok(conv) : notFound(path);
    }
    if (method === 'PATCH') {
      const title = (req.body as { title?: string } | null)?.title ?? '';
      return state.renameConversation(id, title) ? ok(null, 204) : notFound(path);
    }
    if (method === 'DELETE') {
      return state.deleteConversation(id) ? ok(null, 204) : notFound(path);
    }
  }
  if (method === 'POST' && /^\/api\/chat\/messages\/[^/]+\/feedback$/.test(path)) {
    return ok({ saved: true }, 201);
  }

  // Knowledge Documents
  if (method === 'GET' && path === '/api/knowledge/documents') {
    return ok(state.listDocuments(params));
  }
  if (method === 'POST' && path === '/api/knowledge/documents/reprocess') {
    const body = req.body as { source?: string | null; onlyOutdated?: boolean } | null;
    return ok({ jobIds: state.reprocess(body?.source, body?.onlyOutdated ?? false).jobIds }, 202);
  }
  const docSubMatch = /^\/api\/knowledge\/documents\/([^/]+)(?:\/(preview|chunks|download))?$/.exec(path);
  if (docSubMatch && method === 'GET') {
    const id = decodeURIComponent(docSubMatch[1]);
    const sub = docSubMatch[2];
    if (!sub) {
      const detail = state.getDocument(id);
      return detail ? ok(detail) : notFound(path);
    }
    if (sub === 'preview') {
      const preview = state.getDocumentPreview(id);
      return preview ? ok(preview) : notFound(path);
    }
    if (sub === 'chunks') {
      if (!state.getDocument(id)) return notFound(path);
      return ok(state.getDocumentChunks(id));
    }
    if (sub === 'download') {
      if (!state.getDocument(id)) return notFound(path);
      return req.responseType === 'arraybuffer'
        ? ok(state.downloadDocumentArrayBuffer(id))
        : ok(state.downloadDocumentBlob(id));
    }
  }

  // Review Queue
  if (method === 'GET' && path === '/api/review/items') {
    return ok(state.listReviewItems(params));
  }
  const reviewDecisionMatch = /^\/api\/review\/items\/([^/]+)\/decision$/.exec(path);
  if (reviewDecisionMatch && method === 'POST') {
    const result = state.submitReviewDecision(
      decodeURIComponent(reviewDecisionMatch[1]),
      (req.body as Record<string, unknown>) ?? {},
    );
    if (result.ok) return ok(result.value);
    const title = result.status === 404 ? 'Not Found' : result.status === 409 ? 'Conflict' : 'Bad Request';
    return problem(result.status, title, result.message, path, { code: result.code });
  }

  // Ingestion Jobs & Uploads
  if (method === 'POST' && path === '/api/ingestion/uploads') {
    const form = req.body instanceof FormData ? req.body : null;
    const file = form?.get('file');
    const fileBlob = file instanceof File ? file : null;
    const fileName = fileBlob ? fileBlob.name : 'demo-upload.md';
    const mimeType = fileBlob ? fileBlob.type : 'text/markdown';
    const size = fileBlob ? fileBlob.size : 1024;
    const maxUploadBytes = state.getAdminSettings().maxUploadBytes;

    if (size > maxUploadBytes) {
      return throwError(
        () =>
          new HttpErrorResponse({
            status: 413,
            statusText: 'Payload Too Large',
            url: path,
            error: {
              title: 'Payload Too Large',
              detail: `Uploaded file exceeds maximum allowed size of ${maxUploadBytes} bytes.`,
            },
          }),
      );
    }

    const ext = fileName.includes('.') ? `.${fileName.split('.').pop()!.toLowerCase()}` : '.txt';
    const allowedDemoExtensions = new Set(['.pdf', '.md', '.txt', '.yaml', '.yml', '.json', '.cs', '.ts']);
    if (!allowedDemoExtensions.has(ext)) {
      return throwError(
        () =>
          new HttpErrorResponse({
            status: 415,
            statusText: 'Unsupported Media Type',
            url: path,
            error: {
              title: 'Unsupported Media Type',
              detail: `File format '${ext}' requires the full backend ParseWorker; the static GitHub Pages demo supports PDF and UTF-8 text/code formats.`,
            },
          }),
      );
    }

    if (fileBlob) {
      return from(fileBlob.arrayBuffer()).pipe(
        map((ab) => {
          const bytes = new Uint8Array(new ArrayBuffer(ab.byteLength));
          bytes.set(new Uint8Array(ab));
          return new HttpResponse({
            status: 202,
            body: structuredClone(state.uploadDocument(fileName, mimeType, size, fileBlob, bytes)),
          });
        }),
      );
    }
    return ok(state.uploadDocument(fileName, mimeType, size, null, null), 202);
  }
  if (path === '/api/ingestion/jobs') {
    if (method === 'GET') return ok(state.listJobs(params));
    if (method === 'POST') {
      const src = (req.body as { source?: string } | null)?.source ?? 'plant-drawings';
      return ok(state.startJob(src), 202);
    }
  }
  const jobMatch = /^\/api\/ingestion\/jobs\/([^/]+)$/.exec(path);
  if (jobMatch && method === 'GET') {
    const job = state.getJob(decodeURIComponent(jobMatch[1]));
    return job ? ok(job) : notFound(path);
  }

  // Approvals & Workflows
  if (method === 'GET' && path === '/api/approvals') {
    return ok(state.listApprovals());
  }
  const approvalMatch = /^\/api\/approvals\/([^/]+)(?:\/(decision|reauthorize))?$/.exec(path);
  if (approvalMatch) {
    const id = decodeURIComponent(approvalMatch[1]);
    const sub = approvalMatch[2];
    if (!sub && method === 'GET') {
      const detail = state.getApproval(id);
      return detail ? ok(detail) : notFound(path);
    }
    if (sub === 'decision' && method === 'POST') {
      const result = state.decideApproval(id, (req.body as Record<string, unknown>) ?? {});
      if (result.ok) return ok(result.value);
      const title =
        result.status === 404
          ? 'Not Found'
          : result.status === 403
            ? 'Forbidden'
            : result.status === 409
              ? 'Conflict'
              : 'Bad Request';
      return problem(result.status, title, result.message, path, {
        code: result.code,
        ...(result.approval ? { approval: structuredClone(result.approval) } : {}),
      });
    }
    if (sub === 'reauthorize' && method === 'POST') {
      const body = req.body as { expectedRowVersion?: unknown; expectedPayloadHash?: unknown } | null;
      if (
        !body ||
        typeof body.expectedRowVersion !== 'number' ||
        typeof body.expectedPayloadHash !== 'string' ||
        body.expectedPayloadHash.trim().length === 0
      ) {
        return problem(400, 'Bad Request', 'ExpectedRowVersion and ExpectedPayloadHash are required.', path);
      }
      const result = state.reauthorizeApproval(id, {
        expectedRowVersion: body.expectedRowVersion,
        expectedPayloadHash: body.expectedPayloadHash,
      });
      if (result.ok) return ok(result.value);
      const title =
        result.status === 404
          ? 'Not Found'
          : result.status === 403
            ? 'Forbidden'
            : result.status === 409
              ? 'Conflict'
              : 'Bad Request';
      return problem(result.status, title, result.message, path, {
        code: result.code,
        ...(result.approval ? { approval: structuredClone(result.approval) } : {}),
      });
    }
  }
  const workflowMatch = /^\/api\/workflows\/([^/]+)$/.exec(path);
  if (workflowMatch && method === 'GET') {
    const wf = state.getWorkflowRun(decodeURIComponent(workflowMatch[1]));
    return wf ? ok(wf) : notFound(path);
  }

  // Service Graph
  if (method === 'GET' && path === '/api/graph/limits') {
    return ok(state.getGraphLimits());
  }
  if (method === 'GET' && path === '/api/graph/nodes') {
    return ok(state.searchGraphNodes(params.get('q') ?? ''));
  }
  const graphImpactMatch = /^\/api\/graph\/nodes\/([^/]+)\/impact$/.exec(path);
  if (graphImpactMatch && method === 'GET') {
    const nodeId = decodeURIComponent(graphImpactMatch[1]);
    const direction = (params.get('direction') as GraphDirection | null) ?? 'both';
    const depth = Number(params.get('depth') ?? 2);
    const impact = state.getGraphImpact(nodeId, direction, depth);
    return impact ? ok(impact) : notFound(path);
  }
  const edgeEvMatch = /^\/api\/graph\/edges\/([^/]+)\/evidence$/.exec(path);
  if (edgeEvMatch && method === 'GET') {
    const ev = state.getGraphEdgeEvidence(decodeURIComponent(edgeEvMatch[1]));
    return ev ? ok(ev) : notFound(path);
  }

  // API Contracts
  if (method === 'GET' && path === '/api/contracts') {
    return ok(state.listContracts(params));
  }
  const contractMatch = /^\/api\/contracts\/([^/]+)$/.exec(path);
  if (contractMatch && method === 'GET') {
    const detail = state.getContract(decodeURIComponent(contractMatch[1]));
    return detail ? ok(detail) : notFound(path);
  }

  // Code Explorer
  if (method === 'GET' && path === '/api/code/repositories') {
    return ok(state.listRepositories());
  }
  const repoSyncMatch = /^\/api\/code\/repositories\/([^/]+)\/sync$/.exec(path);
  if (repoSyncMatch && method === 'POST') {
    return ok(state.syncRepository(decodeURIComponent(repoSyncMatch[1])));
  }
  if (method === 'GET' && path === '/api/code/symbols') {
    return ok(state.searchCodeSymbols(params));
  }
  const snapMatch = /^\/api\/code\/snapshots\/([^/]+)\/([^/]+)\/(.+)$/.exec(path);
  if (snapMatch && method === 'GET') {
    const repo = decodeURIComponent(snapMatch[1]);
    const commit = decodeURIComponent(snapMatch[2]);
    const relPath = snapMatch[3]
      .split('/')
      .map((s) => decodeURIComponent(s))
      .join('/');
    const snap = state.getCodeSnapshot(repo, commit, relPath);
    return snap ? ok(snap) : notFound(path);
  }

  // Audit Log
  if (method === 'GET' && path === '/api/audit') {
    return ok(state.listAuditEntries(params));
  }
  if (method === 'GET' && path === '/api/audit/verify') {
    return ok(state.verifyAuditChain());
  }
  if (method === 'GET' && path === '/api/audit/export') {
    return ok(state.exportAuditBlob(params.get('format') ?? 'json', params));
  }

  // Evaluation
  if (path === '/api/eval/runs') {
    if (method === 'GET') return ok(state.listEvalRuns());
    if (method === 'POST') return ok(state.runEval(params.get('mode') ?? 'smoke'), 201);
  }
  if (method === 'GET' && path === '/api/eval/runs/compare') {
    return ok(state.compareEvalRuns(params.get('baselineId') ?? '', params.get('candidateId') ?? ''));
  }

  // Privacy DSR
  if (path === '/api/privacy/data-subject-requests') {
    if (method === 'GET') return ok(state.listDsrs(params.get('subjectId')));
    if (method === 'POST') return ok(state.createDsr(req.body as never), 201);
  }
  const dsrMatch = /^\/api\/privacy\/data-subject-requests\/([^/]+)(?:\/(export))?$/.exec(path);
  if (dsrMatch && method === 'GET') {
    const id = decodeURIComponent(dsrMatch[1]);
    if (dsrMatch[2] === 'export') {
      const dsr = state.getDsr(id);
      if (!dsr) return notFound(path);
      if (dsr.type !== 'Export' || dsr.status !== 'Completed') {
        return problem(
          409,
          'Conflict',
          'Export blob is only available for completed Export data subject requests.',
          path,
        );
      }
      const blob = state.downloadDsrExportBlob(id);
      return blob ? ok(blob) : notFound(path);
    }
    const dsr = state.getDsr(id);
    return dsr ? ok(dsr) : notFound(path);
  }

  // Admin
  if (path === '/api/admin/sources' && method === 'GET') {
    return ok(state.listAdminSources());
  }
  const adminSrcEgressMatch = /^\/api\/admin\/sources\/([^/]+)\/external-egress$/.exec(path);
  if (adminSrcEgressMatch && method === 'PUT') {
    const updated = state.updateAdminSourceEgress(decodeURIComponent(adminSrcEgressMatch[1]), req.body as never);
    return updated ? ok(updated) : notFound(path);
  }
  const adminSrcMatch = /^\/api\/admin\/sources\/([^/]+)$/.exec(path);
  if (adminSrcMatch && method === 'PUT') {
    return ok(state.upsertAdminSource(decodeURIComponent(adminSrcMatch[1]), req.body as never));
  }
  if (path === '/api/admin/jobs' && method === 'GET') {
    return ok(state.listAdminJobs(params));
  }
  const adminJobRetryMatch = /^\/api\/admin\/jobs\/([^/]+)\/retry$/.exec(path);
  if (adminJobRetryMatch && method === 'POST') {
    const job = state.retryAdminJob(decodeURIComponent(adminJobRetryMatch[1]));
    return job ? ok(job) : notFound(path);
  }
  if (path === '/api/admin/formats' && method === 'GET') {
    return ok(state.listAdminFormats());
  }
  const adminFmtMatch = /^\/api\/admin\/formats\/([^/]+)$/.exec(path);
  if (adminFmtMatch && method === 'PUT') {
    return ok(state.upsertAdminFormat(decodeURIComponent(adminFmtMatch[1]), req.body as never));
  }
  if (path === '/api/admin/document-types' && method === 'GET') {
    return ok(state.listAdminDocumentTypes());
  }
  const adminDtMatch = /^\/api\/admin\/document-types\/([^/]+)$/.exec(path);
  if (adminDtMatch && method === 'PUT') {
    return ok(state.upsertAdminDocumentType(decodeURIComponent(adminDtMatch[1]), req.body as never));
  }
  if (path === '/api/admin/templates' && method === 'GET') {
    return ok(state.listAdminTemplates());
  }
  const adminTplMatch = /^\/api\/admin\/templates\/([^/]+)$/.exec(path);
  if (adminTplMatch && method === 'PUT') {
    return ok(state.upsertAdminTemplate(decodeURIComponent(adminTplMatch[1]), req.body as never));
  }
  if (path === '/api/admin/index-profiles' && method === 'GET') {
    return ok(state.listAdminIndexProfiles());
  }
  const adminProfileBindMatch = /^\/api\/admin\/index-profiles\/([^/]+)\/providers$/.exec(path);
  if (adminProfileBindMatch && method === 'PUT') {
    const updated = state.bindAdminProfileProviders(decodeURIComponent(adminProfileBindMatch[1]), req.body as never);
    return updated ? ok(updated) : notFound(path);
  }
  const adminProfileMatch = /^\/api\/admin\/index-profiles\/([^/]+)$/.exec(path);
  if (adminProfileMatch && method === 'PUT') {
    return ok(state.upsertAdminIndexProfile(decodeURIComponent(adminProfileMatch[1]), req.body as never));
  }
  if (path === '/api/admin/ai-providers' && method === 'GET') {
    return ok(state.listAdminAiProviders());
  }
  const adminAiTestMatch = /^\/api\/admin\/ai-providers\/([^/]+)\/test-connection$/.exec(path);
  if (adminAiTestMatch && method === 'POST') {
    return ok(state.testAdminAiProviderConnection(decodeURIComponent(adminAiTestMatch[1])));
  }
  const adminAiMatch = /^\/api\/admin\/ai-providers\/([^/]+)$/.exec(path);
  if (adminAiMatch && method === 'PUT') {
    return ok(state.upsertAdminAiProvider(decodeURIComponent(adminAiMatch[1]), req.body as never));
  }
  if (path === '/api/admin/settings') {
    if (method === 'GET') return ok(state.getAdminSettings());
    if (method === 'PUT') return ok(state.updateAdminSettings(req.body as never));
  }
  if (path === '/api/admin/reprocess' && method === 'POST') {
    const body = req.body as { source?: string | null; onlyOutdated?: boolean } | null;
    return ok({ queuedJobIds: state.reprocess(body?.source, body?.onlyOutdated ?? false).queuedJobIds }, 202);
  }

  return notFound(path);
};
