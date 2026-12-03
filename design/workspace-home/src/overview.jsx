import { useState } from "react";
import { Badge as AntBadge, Menu, Table, Tag, Timeline } from "antd";
import {
  ArrowRight,
  ArrowUpRight,
  Bell,
  CalendarDays,
  Check,
  ChevronDown,
  ChevronsUpDown,
  CircleHelp,
  ClipboardCheck,
  History,
  Inbox,
  LayoutGrid,
  LibraryBig,
  Link2,
  Plus,
  Search,
  Settings2,
  Sparkles,
  Upload,
  Video,
} from "lucide-react";
import { Button } from "./ui/button";
import { Card } from "./ui/card";
import { Tabs, TabsContent, TabsList, TabsTrigger } from "./ui/tabs";
import { activity, meetings } from "./data";
import { Brand, IconButton, Profile } from "./shared";

const menu = [
  { key: "home", icon: <LayoutGrid />, label: "Overview" },
  { key: "meetings", icon: <Video />, label: "Meetings" },
  {
    key: "review",
    icon: <Inbox />,
    label: (
      <span className="menu-label">
        Review inbox <span className="nav-count">3</span>
      </span>
    ),
  },
  { key: "decisions", icon: <LibraryBig />, label: "Decisions" },
  { key: "confirmed", icon: <ClipboardCheck />, label: "Confirmed tasks" },
  { key: "activity", icon: <History />, label: "Activity" },
];
const metricCards = [
  {
    icon: Video,
    color: "blue",
    label: "Meetings in the past 7 days",
    value: "04",
    sub: "Across 2 transcript sources",
    filter: "all",
  },
  {
    icon: Inbox,
    color: "apricot",
    label: "Awaiting review",
    value: "03",
    sub: "6 draft outcomes to verify",
    filter: "review",
  },
  {
    icon: ClipboardCheck,
    color: "green",
    label: "Confirmed outcomes",
    value: "08",
    sub: "In the past 7 days",
    filter: "confirmed",
  },
];
const featuredMeeting = meetings.find(({ id }) => id === "launch");
const activityIcons = { check: Check, sparkles: Sparkles, upload: Upload };

function meetingStatus(status) {
  return (
    <Tag
      className={status === "Confirmed" ? "row-tag green" : "row-tag apricot"}
      bordered={false}
    >
      <span />
      {status}
    </Tag>
  );
}

export function WorkspaceOverview({ open, selectMeeting }) {
  const [filter, setFilter] = useState("all");
  const [item, setItem] = useState("home");

  function showMeetings(next) {
    setFilter(next);
    document
      .getElementById("meeting-section")
      ?.scrollIntoView({ block: "nearest" });
  }

  function navigate(key) {
    if (key === "home") {
      setItem(key);
      setFilter("all");
      window.scrollTo(0, 0);
    } else if (key === "meetings" || key === "review" || key === "confirmed") {
      setItem(key);
      showMeetings(
        { meetings: "all", review: "review", confirmed: "confirmed" }[key],
      );
    } else if (key === "activity") {
      setItem(key);
      document
        .getElementById("activity-section")
        ?.scrollIntoView({ block: "nearest" });
    } else {
      open("Decision ledger");
    }
  }

  const columns = [
    {
      title: "Meeting",
      dataIndex: "title",
      key: "title",
      render: (title, record) => (
        <button className="meeting-name" onClick={() => selectMeeting(record)}>
          <span className={"tile-icon " + record.color}>
            <Video size={16} />
          </span>
          <span>
            <b>{title}</b>
            <small>{record.source}</small>
          </span>
        </button>
      ),
    },
    {
      title: "Date",
      dataIndex: "date",
      key: "date",
      responsive: ["sm"],
      render: (date) => date.replace(", 2026", ""),
    },
    {
      title: "Status",
      dataIndex: "status",
      key: "status",
      render: meetingStatus,
    },
    {
      title: "",
      key: "open",
      align: "right",
      width: 50,
      responsive: ["sm"],
      render: (_, record) => (
        <IconButton
          label={"Open " + record.title}
          onClick={() => selectMeeting(record)}
        >
          <ArrowUpRight size={17} />
        </IconButton>
      ),
    },
  ];
  const rows =
    filter === "all"
      ? meetings
      : meetings.filter(
          (meeting) =>
            meeting.status ===
            (filter === "review" ? "Needs review" : "Confirmed"),
        );

  return (
    <div className="overview">
      <aside className="overview-sidebar">
        <a
          className="overview-brand"
          href="/workspace-overview"
          aria-label="TeamTrace home"
        >
          <Brand />
        </a>
        <button className="workspace-switch" onClick={() => open("workspace")}>
          <span className="workspace-initial">P</span>
          <span>
            <b>Product team</b>
            <small>Acme Studio</small>
          </span>
          <ChevronsUpDown size={16} />
        </button>
        <p className="nav-caption">WORKSPACE</p>
        <Menu
          className="overview-menu"
          mode="inline"
          selectedKeys={[item]}
          items={menu}
          onClick={({ key }) => navigate(key)}
        />
        <div className="sidebar-bottom">
          <button onClick={() => open("Workspace settings")}>
            <Settings2 size={17} /> Workspace settings
          </button>
          <button onClick={() => open("Help center")}>
            <CircleHelp size={17} /> Help center
          </button>
          <div className="sidebar-profile">
            <Profile />
            <div>
              <b>Linh Nguyen</b>
              <small>Reviewer</small>
            </div>
            <IconButton label="Open profile" onClick={() => open("profile")}>
              <ChevronDown size={16} />
            </IconButton>
          </div>
        </div>
      </aside>
      <div className="overview-main">
        <header className="overview-topbar">
          <div className="breadcrumbs">
            <span>Workspace</span>
            <span>/</span>
            <b>Overview</b>
          </div>
          <div className="overview-tools">
            <button className="overview-search" onClick={() => open("search")}>
              <Search size={17} />
              <span>Search meetings</span>
              <kbd>Ctrl K</kbd>
            </button>
            <IconButton
              label="Notifications"
              className="notifications-button"
              onClick={() => open("notifications")}
            >
              <AntBadge dot offset={[-2, 2]}>
                <Bell size={19} />
              </AntBadge>
            </IconButton>
            <Button className="import-button" onClick={() => open("upload")}>
              <Plus size={17} /> Add transcript
            </Button>
          </div>
        </header>
        <main className="overview-content">
          <div className="overview-heading">
            <div>
              <h1>Workspace overview</h1>
              <p>
                Track transcripts, review drafts, and follow confirmed outcomes.
              </p>
            </div>
            <div className="date-chip">
              <CalendarDays size={16} /> Tuesday, December 1
            </div>
          </div>

          <Card className="review-banner">
            <div className="banner-copy">
              <div className="banner-kicker">
                <Sparkles size={15} /> READY FOR REVIEW
              </div>
              <h2>Q4 Launch Readiness</h2>
              <p>3 AI drafts are ready to check against the transcript.</p>
              <div className="banner-actions">
                <Button
                  className="banner-primary"
                  onClick={() => selectMeeting(featuredMeeting)}
                >
                  View meeting <ArrowRight size={16} />
                </Button>
                <button
                  className="banner-link"
                  onClick={() => navigate("review")}
                >
                  View inbox <ArrowUpRight size={15} />
                </button>
              </div>
            </div>
            <div className="banner-art" aria-hidden="true" />
          </Card>

          <div className="overview-metrics">
            {metricCards.map(
              ({ icon: Icon, color, label, value, sub, filter: next }) => (
                <Card className="metric-card" key={label}>
                  <button
                    onClick={() =>
                      navigate(
                        {
                          all: "meetings",
                          review: "review",
                          confirmed: "confirmed",
                        }[next],
                      )
                    }
                  >
                    <div className="metric-top">
                      <span className={"tile-icon " + color}>
                        <Icon size={18} />
                      </span>
                      <ArrowUpRight size={16} className="metric-arrow" />
                    </div>
                    <p>{label}</p>
                    <strong>{value}</strong>
                    <small>{sub}</small>
                  </button>
                </Card>
              ),
            )}
          </div>

          <div className="overview-panels">
            <section id="meeting-section" aria-labelledby="meeting-list-title">
              <div className="section-heading">
                <h2 id="meeting-list-title">Recent meetings</h2>
                <button onClick={() => navigate("meetings")}>
                  All meetings <ArrowRight size={15} />
                </button>
              </div>
              <Card className="meetings-card">
                <Tabs value={filter} onValueChange={setFilter}>
                  <TabsList aria-label="Filter meetings">
                    <TabsTrigger value="all">
                      All <span>4</span>
                    </TabsTrigger>
                    <TabsTrigger value="review">
                      Needs review <span>3</span>
                    </TabsTrigger>
                    <TabsTrigger value="confirmed">Confirmed</TabsTrigger>
                  </TabsList>
                  <TabsContent value={filter} className="meeting-table">
                    <Table
                      rowKey="id"
                      columns={columns}
                      dataSource={rows}
                      pagination={false}
                      size="small"
                    />
                  </TabsContent>
                </Tabs>
              </Card>
            </section>
            <section id="activity-section" aria-labelledby="activity-title">
              <div className="section-heading">
                <h2 id="activity-title">Activity</h2>
                <button onClick={() => open("Activity history")}>
                  View history <ArrowRight size={15} />
                </button>
              </div>
              <Card className="activity-card">
                <Timeline
                  items={activity.map(
                    ({ icon, color, title, detail, time }) => {
                      const ActivityIcon = activityIcons[icon];
                      return {
                        icon: (
                          <span className={"tile-icon " + color}>
                            <ActivityIcon size={15} />
                          </span>
                        ),
                        content: (
                          <div className="activity-copy">
                            <strong>{title}</strong>
                            <p>{detail}</p>
                            <small>{time}</small>
                          </div>
                        ),
                      };
                    },
                  )}
                />
                <div className="activity-note">
                  <Link2 size={16} />
                  <p>
                    Confirmed outcomes keep a link to their source transcript.
                  </p>
                </div>
              </Card>
            </section>
          </div>
        </main>
      </div>
    </div>
  );
}
