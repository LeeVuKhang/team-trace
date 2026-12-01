import { useEffect, useState } from "react";
import { Alert, Avatar, Badge as AntBadge, List } from "antd";
import {
  AlignLeft,
  ArrowLeft,
  ArrowRight,
  ArrowUpRight,
  Bell,
  CalendarDays,
  Check,
  ChevronDown,
  ChevronRight,
  CircleCheck,
  Clock3,
  FileText,
  Inbox,
  Link2,
  ListTodo,
  Plus,
  Search,
  Sparkles,
  Video,
} from "lucide-react";
import { Badge } from "./ui/badge";
import { Button } from "./ui/button";
import { Card } from "./ui/card";
import { Tabs, TabsContent, TabsList, TabsTrigger } from "./ui/tabs";
import { meetings } from "./data";
import { Brand, IconButton, Profile } from "./shared";

const reviewMeetings = meetings.filter((meeting) => meeting.outcomes?.length);

function EvidenceLine({ line, active = false }) {
  return (
    <div className={"evidence-line" + (active ? " active" : "")}>
      <div className="cue-header">
        <time>{line.time}</time>
        <strong>{line.speaker}</strong>
        {active && <Link2 size={15} aria-label="Linked to current draft" />}
      </div>
      <p>“{line.quote}”</p>
    </div>
  );
}

export function ReviewDesk({ open, meeting, selectMeeting }) {
  const [index, setIndex] = useState(0);
  const [confirmed, setConfirmed] = useState({});
  const [tab, setTab] = useState("draft");
  const [queueOnly, setQueueOnly] = useState(false);
  const [evidence, setEvidence] = useState(false);
  const outcomes = meeting.outcomes ?? [];
  const draft = outcomes[index];
  const confirmedInMeeting = confirmed[meeting.id] ?? [];
  const isConfirmed = confirmedInMeeting.includes(index);
  const pending = (item) => item.drafts - (confirmed[item.id]?.length ?? 0);
  const queue = queueOnly
    ? reviewMeetings.filter((item) => pending(item) > 0)
    : reviewMeetings;

  useEffect(() => {
    const initial = reviewMeetings.find(
      (item) => item.id === new URLSearchParams(location.search).get("meeting"),
    );
    if (initial) selectMeeting(initial);
  }, []);

  useEffect(() => {
    setIndex(0);
    setTab("draft");
    setEvidence(false);
  }, [meeting.id]);

  function move(next) {
    setIndex(next);
    setEvidence(false);
  }

  return (
    <div className="desk">
      <header className="desk-header">
        <div className="desk-header-inner">
          <a href="/review-desk" aria-label="TeamTrace home">
            <Brand />
          </a>
          <button className="desk-workspace" onClick={() => open("workspace")}>
            Product team <ChevronDown size={14} />
          </button>
          <nav className="desk-nav" aria-label="Workspace">
            <a href="/review-desk" aria-current="page">
              Review desk
            </a>
            <a href="/workspace-overview#meeting-section">Meetings</a>
            <a href="/workspace-overview#activity-section">Activity</a>
          </nav>
          <div className="desk-tools">
            <IconButton label="Search meetings" onClick={() => open("search")}>
              <Search size={20} />
            </IconButton>
            <IconButton
              label="Notifications"
              onClick={() => open("notifications")}
            >
              <Bell size={19} />
            </IconButton>
            <button
              className="desk-profile"
              aria-label="Open profile"
              onClick={() => open("profile")}
            >
              <Profile />
            </button>
          </div>
        </div>
      </header>

      <main className="desk-main">
        <div className="desk-hero">
          <div>
            <div className="desk-today">
              <CalendarDays size={15} /> Tuesday, December 1
            </div>
            <h1>
              Review desk<span>.</span>
            </h1>
            <p>
              Review AI drafts alongside the transcript, one outcome at a time.
            </p>
          </div>
          <Button
            variant="outline"
            onClick={() => open("upload")}
            className="desk-import"
          >
            <Plus size={17} /> Add transcript
          </Button>
        </div>

        <div className="desk-columns">
          <Card className="desk-panel queue-panel">
            <div className="desk-panel-header">
              <span>
                <Inbox size={17} /> Review queue
              </span>
              <Badge className="queue-count">
                {reviewMeetings.filter((item) => pending(item) > 0).length}
              </Badge>
            </div>
            <div className="queue-label">
              <button
                className={!queueOnly ? "active" : ""}
                aria-pressed={!queueOnly}
                onClick={() => setQueueOnly(false)}
              >
                All in queue
              </button>
              <button
                className={queueOnly ? "active" : ""}
                aria-pressed={queueOnly}
                onClick={() => setQueueOnly(true)}
              >
                Pending
              </button>
            </div>
            <List
              className="queue-list"
              dataSource={queue}
              renderItem={(item) => (
                <List.Item className={meeting.id === item.id ? "active" : ""}>
                  <button
                    onClick={() => selectMeeting(item)}
                    aria-current={meeting.id === item.id ? "true" : undefined}
                  >
                    <time>
                      {item.shortDate} <i /> {item.duration}
                    </time>
                    <strong>{item.title}</strong>
                    <span className="queue-state">
                      <AntBadge color={pending(item) ? "#a74730" : "#267457"} />
                      {pending(item)
                        ? pending(item) +
                          (pending(item) === 1 ? " draft" : " drafts")
                        : "Reviewed"}
                    </span>
                    <ChevronRight className="queue-chevron" size={16} />
                  </button>
                </List.Item>
              )}
            />
            <a
              href="/workspace-overview#meeting-section"
              className="archive-link"
            >
              Browse all meetings <ArrowUpRight size={15} />
            </a>
          </Card>

          <Card className="desk-panel draft-panel">
            <div className="desk-panel-header">
              <span>
                <Video size={17} /> {meeting.title}
              </span>
              <button
                className="inline-icon"
                aria-label="Meeting summary"
                title="Meeting summary"
                onClick={() => setTab("summary")}
              >
                <ArrowUpRight size={17} />
              </button>
            </div>
            <div className="draft-context">
              {meeting.source} <i /> {meeting.duration} <i /> {meeting.people}{" "}
              participants
            </div>
            <Tabs value={tab} onValueChange={setTab} className="draft-tabs">
              <TabsList variant="line" aria-label="Meeting views">
                <TabsTrigger value="draft">Review outcomes</TabsTrigger>
                <TabsTrigger value="summary">Meeting summary</TabsTrigger>
              </TabsList>
              <TabsContent value="draft">
                {draft ? (
                  <div className="draft-body">
                    <div className="draft-pagination">
                      <span>
                        OUTCOME {String(index + 1).padStart(2, "0")} /{" "}
                        {String(outcomes.length).padStart(2, "0")}
                      </span>
                      <div>
                        <IconButton
                          label="Previous outcome"
                          disabled={index === 0}
                          onClick={() => move(index - 1)}
                        >
                          <ArrowLeft size={16} />
                        </IconButton>
                        <IconButton
                          label="Next outcome"
                          disabled={index === outcomes.length - 1}
                          onClick={() => move(index + 1)}
                        >
                          <ArrowRight size={16} />
                        </IconButton>
                      </div>
                    </div>
                    <div className="draft-badges">
                      <Badge variant="outline">
                        <ListTodo size={13} /> {draft.kind}
                      </Badge>
                      <Badge
                        className={isConfirmed ? "reviewed-flag" : "ai-flag"}
                      >
                        {isConfirmed ? (
                          <Check size={14} />
                        ) : (
                          <Sparkles size={13} />
                        )}
                        {isConfirmed ? "Confirmed" : "AI draft"}
                      </Badge>
                    </div>
                    <h2>{draft.title}</h2>
                    {draft.kind === "Action item" && (
                      <dl className="draft-metadata">
                        <div>
                          <dt>Proposed owner</dt>
                          <dd>
                            <Avatar size={24}>{draft.initials}</Avatar>
                            {draft.owner || "Unassigned"}
                          </dd>
                        </div>
                        <div>
                          <dt>Proposed due date</dt>
                          <dd>
                            <CalendarDays size={16} />
                            {draft.due || "Unspecified"}
                          </dd>
                        </div>
                      </dl>
                    )}
                    <button
                      className="evidence-link"
                      onClick={() => {
                        setEvidence(true);
                        document
                          .getElementById("source-panel")
                          ?.scrollIntoView({ block: "nearest" });
                        document
                          .getElementById("source-panel")
                          ?.focus({ preventScroll: true });
                      }}
                    >
                      <Link2 size={17} />
                      <span>Transcript evidence</span>
                      <time>{draft.time}</time>
                      <ArrowUpRight size={15} />
                    </button>
                    <div className="draft-footer">
                      <Button
                        className="confirm-button"
                        disabled={isConfirmed}
                        onClick={() =>
                          setConfirmed({
                            ...confirmed,
                            [meeting.id]: [...confirmedInMeeting, index],
                          })
                        }
                      >
                        <Check size={17} />{" "}
                        {isConfirmed ? "Outcome confirmed" : "Confirm outcome"}
                      </Button>
                      <Button
                        variant="ghost"
                        className="skip-button"
                        disabled={index === outcomes.length - 1}
                        onClick={() => move(index + 1)}
                      >
                        Skip for now <ArrowRight size={15} />
                      </Button>
                    </div>
                  </div>
                ) : (
                  <div className="draft-body">
                    <p>This meeting has no outcomes awaiting review.</p>
                  </div>
                )}
              </TabsContent>
              <TabsContent value="summary" className="desk-summary">
                <Badge
                  className={outcomes.length ? "ai-flag" : "reviewed-flag"}
                >
                  {outcomes.length ? "AI draft" : "Reviewed"}
                </Badge>
                <h2>Meeting summary</h2>
                <p>{meeting.summary}</p>
              </TabsContent>
            </Tabs>
          </Card>

          <Card
            id="source-panel"
            className={
              "desk-panel source-panel" + (evidence ? " source-focused" : "")
            }
            tabIndex={-1}
          >
            <div className="desk-panel-header">
              <span>
                <FileText size={17} /> Source transcript
              </span>
              {draft && (
                <span className="source-time">
                  <Clock3 size={13} /> {draft.time}
                </span>
              )}
            </div>
            <div className="source-file">
              <AlignLeft size={16} />{" "}
              <span>
                {meeting.title.toLowerCase().replaceAll(" ", "-")}.vtt
              </span>
            </div>
            {draft ? (
              <div className="evidence-lines">
                {draft.before && <EvidenceLine line={draft.before} />}
                <EvidenceLine line={draft} active />
                {draft.after && <EvidenceLine line={draft.after} />}
              </div>
            ) : (
              <p className="source-empty">
                Select a draft to see its evidence.
              </p>
            )}
            <Alert
              className="source-note"
              type="info"
              showIcon
              icon={<Link2 size={15} />}
              title="Confirmed outcomes retain their transcript link."
            />
          </Card>
        </div>

        <footer className="desk-footer">
          <span>
            <CircleCheck size={16} /> AI drafts require human confirmation.
          </span>
          <ol aria-label="Meeting workflow">
            <li>Transcript</li>
            <ChevronRight size={13} aria-hidden="true" />
            <li>AI draft</li>
            <ChevronRight size={13} aria-hidden="true" />
            <li aria-current="step">Review</li>
            <ChevronRight size={13} aria-hidden="true" />
            <li>Confirmed</li>
          </ol>
        </footer>
      </main>
    </div>
  );
}
