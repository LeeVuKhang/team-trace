import type { AuditEvent, ConfirmedTask, Meeting } from './sample-workspace';

export type MemberRole = 'Owner' | 'Manager' | 'Member' | 'Viewer';
export type IntegrationProvider = 'jira' | 'teams';
export interface WorkspaceData {
  meetings: Meeting[];
  records: ConfirmedTask[];
  auditEvents: AuditEvent[];
}
export interface WorkspaceMember {
  id: string;
  name: string;
  email: string;
  role: MemberRole;
}
export interface WorkspaceInvitation {
  id: string;
  email: string;
  role: MemberRole;
}
export interface IntegrationSettings {
  provider: IntegrationProvider;
  url: string;
  destination: string;
}
export interface WorkspaceNotification {
  id: string;
  title: string;
  description: string;
  category: 'review' | 'activity';
  path: string;
  read: boolean;
}
export interface Workspace extends WorkspaceData {
  id: string;
  name: string;
  description: string;
  members: WorkspaceMember[];
  invitations: WorkspaceInvitation[];
  integrations: IntegrationSettings[];
  notifications: WorkspaceNotification[];
}
export interface AccountProfile {
  name: string;
  email: string;
  jobTitle: string;
  bio: string;
}
export interface NotificationPreferences {
  review: boolean;
  activity: boolean;
}
export interface DirectoryState {
  version: 3;
  activeWorkspaceId: string;
  workspaces: Workspace[];
  profile: AccountProfile;
  preferences: NotificationPreferences;
}
