# Italian translation status

English in `ReferenceManual/` is canonical. Each row is the SHA-256 of
the LF-normalized English HTML this Italian page was translated from
(CRLF checkouts must hash the same). After changing an English chapter,
update `it/{file}` and regenerate this table:

```bash
python3 scripts/sync-reference-manual-it-status.py
```

| File | EN SHA-256 |
|------|------------|
| index.html | b57dfb25a8c09edd549812014b0d94bc417af008857be7346064814545486489 |
| learn.html | f4b8e036a7e92a63aac0e284ca6e8b1063b1cb7c274cc6fdedfed36f6e68305e |
| 01-introduction.html | d77c766ea60e333c8c10aaba6065487046d3fedd23672825e864c776d946fcaf |
| 02-tools.html | cebe7ae9c0964ba8c61c8d0ed7911bf5e9a8f1d5da50701f9a5890397f325408 |
| 03-lexical-structure.html | c8ff1b7f80fea1239378c5da44212f14baa7f4116f3bbe114db5c2b30347b2eb |
| 04-data-types.html | 36c9324aa4482d734ff7d848458c3623f70f753aafb07d8c6938a2ae73b27ea1 |
| 05-variables.html | 02adab185811ba11ceb06ca3575c645c260a11792be6ede7472d45f73ea3570a |
| 06-arrays.html | 04ae447064f32c98c6c36410af43ba71e95425dd84586d8eaf6ccb7d0898f484 |
| 07-expressions.html | 0dcfefb55037d631ef063e855b3d717a3bb2a265ebed9357163bf4a0e56bbbf5 |
| 08-control-structures.html | efca44cee4cf13e2740ecefa2678b548614082bbe9fab7d19b37294e6017c78f |
| 09-functions.html | 08c33ef6d7b9f92304afed826eba57ab6fcf330b86603db77baf1cae2fc5a9c4 |
| 10-prompts.html | cd94fc9f26d7143082cf27cba2c03bc0bab4ac13fee8075fdd1169a4a11690da |
| 11-classes-objects.html | e7fbf396111ce094404d68c3d317d5c67caa30643a10ef165feec2791e817fc8 |
| 12-input-output.html | 4a6b21013912d971070a2d0cf24406139f5e9d8ec9bbe8e97290c8d379e38eff |
| 13-built-in-functions.html | 6dbc0c1713d7f3740b85ee0d11dbb33f3223e0ed4de22f74ede65269b971c490 |
| 14-neural-nets.html | b87944754a36c0368995361a79e9126caf77b4322f161470a66ac91c62e1f134 |
| 15-graphs.html | 52928916cd3f411f22c766c0008f228bf1706e3f45e69cb1a519703b95e31ed5 |
| 16-vectordb.html | bc4ad85a7bd8f11e6f4d300e2e672c25edd14e7f6eb99b7541766c6b69d1f10b |
| 17-database.html | b64e30af3726c18d1ad4b7291384dcd0683d8a6655fed285cc470531d1f15fc6 |
| 18-actors.html | 10f0ad66463a6d784ac0820b03f82b2c6d63b096d36371872baa831ad7b25d3a |
| 19-agent-orchestration.html | a906ddf644e94663b550f2990834b11881dc1d0b84090a43d52546d8bef4aa6d |
| 20-graph-memory.html | f12c1740801d1676c01cf4ec1fb4b7e6c79c6f2fad02bfaceed9c2d4a875b885 |
| 21-mcp-server.html | 74af440f871919a9490e309b21ebe489a7c02be057ded57f7f7988bbf6c795bf |
| 22-acp.html | de2d32f31b2d182517fd5f2a5561dee03786e4290c19627bb2eb2b5064eeed00 |
| 23-durable-workflows.html | dc30e9d750107931575b7f1d1760cce5d12b7f1a339494763f3bf090dacc0725 |
| 24-agentic-runs.html | 88967eec2b14e489d9339cdb578902eb5739cfa3e20a8e2b071ec532e3e8157f |
| 25-web-ui-hub.html | a37dc4218553f2d61f9af3536e0dc6b0e54013d8d9319d2c97593c748604321a |
| 26-web-ui.html | 140c1ace3b22a68c21ee026b21728f076efaf6d067df81b747976eb4da7af412 |
| 27-http-server-html-ui.html | 4c9b78f302b25ab4f37a76dde33a106bcd3d854039d56439f288236d45badae8 |
| 28-browser-javascript-backend.html | 7f6f7aa4ad02c18d4219f487c40d6c4fd24a2061d5a988f181ff1b632abad33b |
| 29-rest-api.html | 6b9e9f7b767e5a9da837af47b96a81576d5bc1d9018a7cb5cb45bf4b92b7374f |
| 30-rest-web-client.html | aa17edb0de140c3f9ddc995b17228eae5004322e3270e6452330c243a6e5037e |
| 31-full-stack-development.html | 2d33685dd6833b815995a17f4b570a855fa01a67cf55e3d0c18fdede8d34ef09 |
| 32-dotnet-interop.html | 01a140e2202373bbb97a610d41f47205d05a321708654f475d52ff4911cb8fc6 |
| 33-device-integration.html | 1e69f533cea63d11a152ab63d1ae3cac84a62ef11e5840d32ccbb72d20590702 |
| 34-personal-assistant.html | b35731eb3434c16ba37226962832a172de15fbbecc2ded71dfcba0aa5388ca88 |
| 35-examples.html | c8f2b652b48066a38c7a292f46bc02b99515fc55a38ced46a1f47671755b9d83 |
| 36-property-testing.html | 1c2b5ff2af4539adb51e382fb3a2e3b9f7b03833ddf9b27da9bed2ea0f7002c8 |
| 37-grammar.html | 22508e249fc4b7900780146e151cf773dee2d9211e50b78164ec9cc800bcce5b |
| 38-appendix.html | e9c162aa9d802513465c48f2c5d059b086337e2df11039823851592c99752fa0 |
| 39-appendix-gpu-billiards.html | 3553580eb0487835300c6255c0f8a17f3a6cdde4685327a29ccbb7c00d4ccd0f |
