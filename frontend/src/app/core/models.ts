export interface User {
  id: string;
  displayName: string;
  email: string;
}
export interface Topic {
  contestId?: string | null;
  id: string;
  name: string;
  parentId: string | null;
  questionCount: number;
}
export interface TopicGuide {
  id: string;
  topicId: string;
  topicName: string;
  createdAt: string;
  model: string;
  promptVersion: string;
  content: {
    overview: string;
    sections: { title: string; explanation: string; example: string }[];
    keyPoints: string[];
    commonMistakes: string[];
    resources: { title: string; url: string; description: string }[];
  };
}
export type Origin = 'PreviousExam' | 'AiGenerated';
export type StudySelectionMode = 'Random' | 'Unanswered' | 'WrongAnswers' | 'SpacedReview';
export type PerformancePeriod = '7d' | '30d' | '90d' | 'all';
export interface StudyModeSummary {
  totalAvailable: number;
  unanswered: number;
  wrongAnswers: number;
  dueForReview: number;
}
export interface WeakTopicSummary {
  topicId: string;
  topicName: string;
  parentTopicName: string | null;
  answered: number;
  correct: number;
  wrong: number;
  accuracy: number;
}
export interface OriginPerformanceSummary {
  origin: Origin;
  answered: number;
  correct: number;
  wrong: number;
  accuracy: number;
}
export interface PerformanceSummary {
  answered: number;
  correct: number;
  wrong: number;
  accuracy: number;
  byOrigin: OriginPerformanceSummary[];
  wrongNotebookCount: number;
  dueForReviewCount: number;
}
export interface TopicPerformanceItem {
  topicId: string;
  topicName: string;
  parentTopicName: string | null;
  answered: number;
  correct: number;
  wrong: number;
  accuracy: number;
  wrongNotebookCount: number;
  dueForReviewCount: number;
}
export interface PerformanceTimelinePoint {
  date: string;
  answered: number;
  correct: number;
  wrong: number;
  accuracy: number;
}
export interface PerformanceReport {
  period: PerformancePeriod;
  origin: Origin | null;
  contestId: string | null;
  summary: PerformanceSummary;
  topics: TopicPerformanceItem[];
  timeline: PerformanceTimelinePoint[];
}
export interface Question {
  contestId?: string | null;
  id: string;
  statement: string;
  origin: Origin;
  board: string;
  exam: string;
  year: number | null;
  sourceUrl: string | null;
  available: boolean;
  topicIds: string[];
  version?: number;
  reportCount?: number;
}
export type QuestionStatusFilter = 'all' | 'available' | 'review';
export interface QuestionBankSummary {
  total: number;
  available: number;
  inReview: number;
  previousExam: number;
  aiGenerated: number;
  boards: string[];
}
export interface QuestionReportItem {
  id: string;
  reason: string;
  createdAt: string;
}
export interface QuestionDetail {
  id: string;
  contestId: string | null;
  version: number;
  available: boolean;
  origin: Origin;
  statement: string;
  alternatives: { id: string; position: number; text: string }[];
  correctIndex: number;
  correctAlternativeId: string;
  topicIds: string[];
  board: string;
  exam: string;
  role: string;
  year: number | null;
  sourceUrl: string | null;
  answerSourceUrl: string | null;
  sourceReference: string | null;
  model: string | null;
  rationale: string | null;
  createdAt: string;
  reports: QuestionReportItem[];
}
export interface UpdateQuestionPayload {
  statement: string;
  alternatives: string[];
  correctIndex: number;
  topicIds: string[];
  board: string;
  exam: string;
  role: string;
  year: number | null;
  sourceUrl: string | null;
  sourceReference: string | null;
  rationale: string | null;
  available: boolean;
  officialAnswerConfirmed: boolean;
}
export interface Page<T> {
  items: T[];
  total: number;
  page: number;
}
export interface StudyItem {
  id: string;
  questionId: string;
  position: number;
  version: number;
  statement: string;
  origin: Origin;
  board: string;
  exam: string;
  role: string;
  year: number | null;
  sourceUrl: string | null;
  sourceReference: string | null;
  alternatives: { id: string; position: number; text: string }[];
  topicIds: string[];
  selectedAlternativeId: string | null;
  correctAlternativeId: string | null;
  isCorrect: boolean | null;
  answeredAt: string | null;
  explanation: string | null;
  preparedExplanation?: string | null;
}
export interface StudySession {
  contestId?: string | null;
  id: string;
  createdAt: string;
  items: StudyItem[];
}
export interface SessionSummary {
  id: string;
  createdAt: string;
  total: number;
  answered: number;
  correct: number;
}
export interface Dashboard {
  topics: number;
  questions: number;
  answered: number;
  correct: number;
  accuracy: number;
  recentSessions: SessionSummary[];
  unansweredCount?: number;
  wrongNotebookCount?: number;
  dueForReviewCount?: number;
  weakestTopics?: WeakTopicSummary[];
}
export interface CalendarEventInput {
  id: string; title: string; kind: string; startsOn: string | null; endsOn: string | null; notes: string;
}
export interface CalendarEvent extends CalendarEventInput {
  source: 'Ai' | 'Manual'; page: number | null; evidence: string;
}
export interface CalendarContest {
  id: string; title: string; role: string; board: string; revision: number; extractedAt: string | null;
  events: CalendarEvent[]; rejected: number;
}
export interface Job {
  id: string;
  kind: 'AnalyzeNotice' | 'GenerateQuestions' | 'SearchSources' | 'GenerateAllTopics' | 'ResearchContest' | 'AnalyzeSimulation' | 'GenerateSimulation' | 'GenerateSimulationPart' | 'PrepareSimulation' | 'GenerateTopicGuide' | 'GenerateTopicGuides' | 'ExtractNoticeDates' | 'ImportExamPdf';
  contestId?: string | null;
  parentJobId?: string | null;
  label?: string | null;
  children?: Job[] | null;
  status: 'Queued' | 'Processing' | 'Completed' | 'Partial' | 'Failed' | 'Paused' | 'Cancelled';
  error: string | null;
  attempts: number;
  createdAt: string;
  result: {
    errorDetails?: ProviderErrorDetails;
    message?: string;
    nextStep?: string;
    total?: number;
    processed?: number;
    completed?: number;
    phase?: string;
    documentsRead?: number;
    sourcesProcessed?: number;
    unreadableSources?: number;
    extractedCandidates?: number;
    chunksProcessed?: number;
    totalChunks?: number;
    sourceFailures?: { host: string; code: string; httpStatus: number | null }[];
    queued?: number;
    running?: number;
    paused?: number;
    cancelled?: number;
    failed?: number;
    imported?: number;
    accepted?: number;
    duplicates?: number;
    rejected?: number;
    rounds?: number;
    stopReason?: 'no_progress' | 'round_limit' | null;
    rejectionReasons?: { code: string; message: string; count: number }[];
    performance?: {
      generationCalls: number; reviewCalls: number;
      generationMilliseconds: number; reviewMilliseconds: number;
      generationInputCharacters: number; reviewInputCharacters: number;
    };
    requested?: number;
    missing?: number;
    board?: string;
    plan?: SimulationPlan;
    sessionId?: string;
    sources?: { title: string; url: string; description: string }[];
  } | null;
}
export interface SimulationSection { name: string; count: number; weight: number; topicIds: string[]; page: number; evidence: string; }
export interface SimulationPlan { totalQuestions: number; durationMinutes: number; sections: SimulationSection[]; notes: string; }
export interface SimulationSummary { id: string; createdAt: string; startedAt: string | null; finishedAt: string | null; total: number; status: 'Pending' | 'Finished'; }
export interface SimulationResult {
  score: number; earned: number; maximum: number; correct: number; unanswered: number; feedback: string;
  sections: { name: string; total: number; answered: number; correct: number; earned: number; maximum: number; feedback: string }[];
}
export interface Simulation {
  id: string; contestId: string; plan: SimulationPlan; startedAt: string | null; finishedAt: string | null;
  deadline: string | null; items: StudyItem[]; result: SimulationResult | null;
}
export interface ProviderErrorDetails {
  provider: string;
  model: string;
  httpStatus: number | null;
  code: string | null;
  type: string | null;
  parameter: string | null;
  requestId: string | null;
  message: string | null;
}
export interface Notice {
  sourceDomains?: string;
  researchAfterAnalysis?: boolean;
  id: string;
  title: string;
  fileName: string;
  role: string;
  board: string;
  createdAt: string;
  topics: { topicId: string; page: number; evidence: string; name?: string }[];
}
export interface ExamSource {
  id: string; contestId: string; topicId: string; topicName: string; title: string;
  url: string; answerUrl: string | null; note: string;
}
export interface Capabilities {
  ai: boolean;
  ocr: boolean;
  automaticExamImport: boolean;
}
export interface ChatGptModel { id: string; name: string; }
export interface ChatGptProfile {
  id: string; label: string; email: string | null; connected: boolean; planEnabled: boolean;
  model: string | null; models: ChatGptModel[];
}
export interface ChatGptStatus {
  source: 'ChatGpt' | 'ApiKey'; ready: boolean; apiKeyConfigured: boolean;
  activeProfileId: string | null; profiles: ChatGptProfile[]; lastError: string | null;
}
