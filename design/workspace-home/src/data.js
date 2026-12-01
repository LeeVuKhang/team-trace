export const meetings = [
  {
    id: "launch",
    title: "Q4 Launch Readiness",
    date: "Dec 1, 2026",
    shortDate: "Today",
    duration: "42 min",
    source: "Microsoft Teams",
    status: "Needs review",
    drafts: 3,
    people: 6,
    color: "lilac",
    summary:
      "The team confirmed the launch scope for December 8. Staging sign-off and the customer rollout sequence are the last dependencies before release.",
    outcomes: [
      {
        kind: "Action item",
        title: "Finalize the staging checklist",
        owner: "Minh Tran",
        initials: "MT",
        due: "Dec 4, 2026",
        time: "24:18",
        speaker: "Minh Tran",
        quote:
          "I’ll finalize the staging checklist by Friday so QA can run through it before the launch.",
        before: {
          time: "23:54",
          speaker: "Linh Nguyen",
          quote:
            "QA needs a final pass before we lock the release plan. What’s still open on staging?",
        },
        after: {
          time: "24:39",
          speaker: "Huy Pham",
          quote:
            "That works. I’ll ask QA to pick it up as soon as you share the checklist.",
        },
      },
      {
        kind: "Decision",
        title: "Keep the December 8 release date",
        owner: "",
        due: "",
        time: "18:02",
        speaker: "Linh Nguyen",
        quote:
          "Let’s keep December 8 on the calendar. If staging slips, we can stagger the customer rollout.",
        before: {
          time: "17:38",
          speaker: "Minh Tran",
          quote: "Do we still have time to get all of the staging checks done?",
        },
        after: {
          time: "18:20",
          speaker: "Huy Pham",
          quote: "I’ll update the release notes with that date.",
        },
      },
      {
        kind: "Action item",
        title: "Share the customer rollout sequence",
        owner: "Huy Pham",
        initials: "HP",
        due: "Dec 7, 2026",
        time: "31:06",
        speaker: "Huy Pham",
        quote:
          "I’ll send the updated rollout order to Customer Success by Monday.",
        before: {
          time: "30:52",
          speaker: "Linh Nguyen",
          quote: "Customer Success will need the rollout order before Tuesday.",
        },
        after: {
          time: "31:19",
          speaker: "Minh Tran",
          quote: "I can include the link in the release checklist.",
        },
      },
    ],
  },
  {
    id: "research",
    title: "Customer Research Debrief",
    date: "Nov 30, 2026",
    shortDate: "Yesterday",
    duration: "36 min",
    source: "VTT upload",
    status: "Needs review",
    drafts: 2,
    people: 4,
    color: "apricot",
    summary:
      "Five interviews surfaced a recurring issue with onboarding instructions. The team agreed to test a shorter welcome flow.",
    outcomes: [
      {
        kind: "Action item",
        title: "Draft a shorter welcome flow",
        owner: "Linh Nguyen",
        initials: "LN",
        due: "Dec 3, 2026",
        time: "16:09",
        speaker: "Linh Nguyen",
        quote:
          "I’ll draft the shorter welcome flow before Thursday so we can test it in the next interviews.",
        before: {
          time: "15:22",
          speaker: "Minh Tran",
          quote:
            "We heard the same confusion about the first step in three interviews.",
        },
        after: {
          time: "16:31",
          speaker: "Huy Pham",
          quote: "I’ll use the draft to prepare the next interview guide.",
        },
      },
      {
        kind: "Decision",
        title: "Test onboarding instructions in the next interviews",
        owner: "",
        due: "",
        time: "20:02",
        speaker: "Minh Tran",
        quote:
          "Let’s test the shorter version in the next round of interviews before changing the live flow.",
      },
    ],
  },
  {
    id: "design",
    title: "Design Systems Sync",
    date: "Nov 27, 2026",
    shortDate: "Nov 27",
    duration: "28 min",
    source: "Microsoft Teams",
    status: "Needs review",
    drafts: 1,
    people: 5,
    color: "blue",
    summary:
      "The team reviewed remaining inconsistencies in focus and disabled states across shared components.",
    outcomes: [
      {
        kind: "Action item",
        title: "Audit focus states in shared components",
        owner: "Huy Pham",
        initials: "HP",
        due: "Dec 4, 2026",
        time: "12:47",
        speaker: "Huy Pham",
        quote:
          "I can check the shared components for missing focus states and send the list on Friday.",
        before: {
          time: "12:08",
          speaker: "Linh Nguyen",
          quote:
            "Can we start with a list of components that need a focus indicator?",
        },
        after: {
          time: "13:02",
          speaker: "Minh Tran",
          quote: "Please include the active workflow screens first.",
        },
      },
    ],
  },
  {
    id: "planning",
    title: "November Sprint Planning",
    date: "Nov 26, 2026",
    shortDate: "Nov 26",
    duration: "48 min",
    source: "Microsoft Teams",
    status: "Confirmed",
    drafts: 0,
    people: 7,
    color: "green",
    summary:
      "The product team confirmed release QA, onboarding research, and the design system audit as sprint priorities.",
  },
];

export const activity = [
  {
    icon: "check",
    color: "green",
    title: "Task confirmed",
    detail: "Linh confirmed “Publish release notes”",
    time: "33 min ago",
  },
  {
    icon: "sparkles",
    color: "lilac",
    title: "AI drafts ready",
    detail: "3 outcomes · Q4 Launch Readiness",
    time: "1 hour ago",
  },
  {
    icon: "upload",
    color: "blue",
    title: "Transcript added",
    detail: "Minh imported a meeting from Teams",
    time: "2 hours ago",
  },
];
