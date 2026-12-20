export type DataSubjectRequestType = 'Export' | 'Delete';

export type DataSubjectRequestStatus = 'Pending' | 'InProgress' | 'Completed' | 'Failed';

export interface CreateDataSubjectRequestPayload {
  type: DataSubjectRequestType;
  subjectId: string | null;
  reason: string | null;
}

export interface DataSubjectRequestResponse {
  id: string;
  type: DataSubjectRequestType;
  subjectId: string;
  status: DataSubjectRequestStatus;
  requestedBy: string;
  requestedAtUtc: string;
  completedAtUtc: string | null;
  failureReason: string | null;
  completedSteps: string[];
}
