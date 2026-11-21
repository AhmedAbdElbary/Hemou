export type HemouRole = 'Reader' | 'Engineer' | 'DocumentController' | 'Approver' | 'Admin';

export interface UserProfile {
  subject: string;
  displayName: string;
  roles: HemouRole[];
}
