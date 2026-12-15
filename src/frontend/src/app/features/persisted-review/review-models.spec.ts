import { EvidenceView, evidencePurposeLabel, groupEvidence } from './review-models';

const cite = (
  segmentId: string,
  purpose: EvidenceView['purpose'],
  startMs = 40_000,
): EvidenceView => ({
  segmentId,
  purpose,
  sequenceNo: 7,
  speakerLabel: 'Lan Nguyen',
  startMs,
  endMs: startMs + 2000,
  content: "I'll collect pricing for both.",
});

describe('groupEvidence', () => {
  it('lists a segment cited for several purposes once, keeping every purpose', () => {
    const groups = groupEvidence([
      cite('a', 'Content'),
      cite('a', 'Owner'),
      cite('b', 'Content', 50_000),
      cite('a', 'Owner'),
    ]);
    expect(groups.map((g) => g.segmentId)).toEqual(['a', 'b']);
    expect(groups[0].purposes).toEqual(['Content', 'Owner']);
    expect(groups[0].content).toBe("I'll collect pricing for both.");
    expect(groups[1].purposes).toEqual(['Content']);
  });

  it('names purposes for reviewers', () => {
    expect((['Content', 'Owner', 'DueDate'] as const).map(evidencePurposeLabel)).toEqual([
      'Content',
      'Assignment',
      'Due date',
    ]);
  });
});
