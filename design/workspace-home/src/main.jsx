import { useEffect, useState } from "react";
import { createRoot } from "react-dom/client";
import { ConfigProvider, Modal, Upload } from "antd";
import { Bell, FileText, Search, UploadCloud } from "lucide-react";
import "@fontsource-variable/plus-jakarta-sans";
import "@fontsource-variable/inter";
import "@fontsource-variable/newsreader";
import "./base.css";
import { Button } from "./ui/button";
import { meetings } from "./data";
import { WorkspaceOverview } from "./overview";
import { ReviewDesk } from "./desk";

const desk = location.pathname.startsWith("/review-desk");

function App() {
  const [dialog, setDialog] = useState(null);
  const [query, setQuery] = useState("");
  const [uploaded, setUploaded] = useState("");
  const [meeting, setMeeting] = useState(meetings[0]);
  const selectMeeting = (next) => {
    setMeeting(next);
    setDialog(desk ? null : "meeting");
  };
  const open = (next) => {
    setQuery("");
    setUploaded("");
    setDialog(next);
  };
  const common = { open, meeting, selectMeeting };

  useEffect(() => {
    function onKeyDown(event) {
      if ((event.metaKey || event.ctrlKey) && event.key.toLowerCase() === "k") {
        event.preventDefault();
        open("search");
      }
    }
    window.addEventListener("keydown", onKeyDown);
    return () => window.removeEventListener("keydown", onKeyDown);
  }, []);

  return (
    <ConfigProvider
      theme={{
        token: {
          colorPrimary: desk ? "#a33d2b" : "#244fd4",
          fontFamily: desk
            ? "Inter Variable, sans-serif"
            : "Plus Jakarta Sans Variable, sans-serif",
          colorText: desk ? "#282820" : "#13213b",
          colorTextSecondary: desk ? "#656258" : "#56647b",
          borderRadius: desk ? 6 : 9,
          fontSize: 14,
        },
      }}
    >
      {desk ? <ReviewDesk {...common} /> : <WorkspaceOverview {...common} />}
      <Modal
        open={!!dialog}
        onCancel={() => setDialog(null)}
        destroyOnHidden
        footer={null}
        title={
          {
            search: "Search meetings",
            upload: "Add transcript",
            notifications: "Notifications",
            meeting: meeting.title,
            workspace: "Product team",
            profile: "Linh Nguyen",
          }[dialog] ?? dialog
        }
      >
        {dialog === "search" && (
          <>
            <label className="dialog-search">
              <Search size={18} />
              <input
                autoFocus
                value={query}
                onChange={(event) => setQuery(event.target.value)}
                placeholder="Search by meeting name"
                aria-label="Meeting name"
              />
            </label>
            <div className="dialog-results">
              {meetings
                .filter((item) =>
                  item.title.toLowerCase().includes(query.toLowerCase()),
                )
                .map((item) => (
                  <Button
                    key={item.id}
                    variant="ghost"
                    onClick={() => selectMeeting(item)}
                  >
                    {item.title}
                  </Button>
                ))}
              {!meetings.some((item) =>
                item.title.toLowerCase().includes(query.toLowerCase()),
              ) && <p>No matching meetings.</p>}
            </div>
          </>
        )}
        {dialog === "upload" && (
          <>
            <p className="dialog-text">
              Select a WebVTT transcript for a meeting.
            </p>
            <Upload.Dragger
              accept=".vtt,text/vtt"
              maxCount={1}
              beforeUpload={(file) => {
                setUploaded(file.name);
                return Upload.LIST_IGNORE;
              }}
            >
              <UploadCloud size={24} style={{ margin: "0 auto 10px" }} />
              <p>Choose a .vtt file or drag it here</p>
            </Upload.Dragger>
            {uploaded && (
              <p className="dialog-text" role="status">
                {uploaded} selected. This sample preview keeps the file on your
                device.
              </p>
            )}
          </>
        )}
        {dialog === "notifications" && (
          <p className="dialog-text">
            <Bell size={16} /> Three drafts are ready in Q4 Launch Readiness.
          </p>
        )}
        {dialog === "meeting" && (
          <div className="dialog-text">
            <p>
              {meeting.source} · {meeting.date} · {meeting.duration}
            </p>
            <p>{meeting.summary}</p>
            {meeting.outcomes?.map((outcome) => (
              <p key={outcome.title}>
                <FileText size={16} /> {outcome.title}
              </p>
            ))}
            {meeting.outcomes?.length > 0 && (
              <Button asChild>
                <a href={"/review-desk?meeting=" + meeting.id}>
                  Open Review Desk
                </a>
              </Button>
            )}
          </div>
        )}
        {dialog === "workspace" && (
          <p className="dialog-text">Product team workspace · Acme Studio</p>
        )}
        {dialog === "profile" && (
          <p className="dialog-text">Workspace reviewer · Product team</p>
        )}
        {![
          "search",
          "upload",
          "notifications",
          "meeting",
          "workspace",
          "profile",
        ].includes(dialog) &&
          dialog && (
            <p className="dialog-text">
              This preview includes sample meetings and transcript review.
            </p>
          )}
      </Modal>
    </ConfigProvider>
  );
}

createRoot(document.getElementById("root")).render(<App />);
