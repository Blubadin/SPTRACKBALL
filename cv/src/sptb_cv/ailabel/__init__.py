"""T35a: AI-assisted labelling tools (packets for an agent, answer validator, evaluator against human MOT boxes).

This package never calls an AI API. A labelling agent (a Claude subagent started by the main session) reads the
packet images and writes ``answer.json`` next to ``packet.json``. Contract: ``docs/contracts/ailabel-v1.md``.
Every label produced this way is AI-made (F-41/F-46) and must be reported as such.
"""
