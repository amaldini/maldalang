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
| index.html | b5c84ebbb09380698d62ceec17baa45afde358cb1cd26b3f761155ee993c394f |
| learn.html | 16f13d0390c5c1f63dd459cc6fe8fa0455c93cfd5f71e8db4410ae3691dda895 |
| 01-introduction.html | 8da3922995896ed35ccbbb3754f1fb424ba6b5e502b2bc0d062a7cfaf2758a7d |
| 02-tools.html | cb8fb428a9149ec759f392e4a11eef68bfdb9c78f4144986b39b510b89872c57 |
| 03-lexical-structure.html | 1f8b91a42d30cfe0ccdb60b4b72b5ec11ae71e9f94fd55e3e679c76e1fd5ca8e |
| 04-data-types.html | 2e03b85da752deae7c8004e0249aef54417f591803896446f8f6c546ee389ac4 |
| 05-variables.html | a1416e6a4da52b1db39486933cae29cae00d1bffd4d4ed269a60fc659c0e2c4c |
| 06-arrays.html | f80b4707b8cedda9adff8a27f9f3c0dc745895c7e384a11123458cda5e731b55 |
| 07-expressions.html | ae5eb43516b08cbc012572541e40eb82f5887896e18b79149e1560d9feb485d5 |
| 08-control-structures.html | 0d5b3a16e695a5275d2cdfc017b3a147ce5ee04300a5e774aaf4fa0e438aaba3 |
| 09-functions.html | c45dd23cb3494cea832158e3230dda59f48a1234489c8fe7018b6288b87cd92b |
| 10-prompts.html | 6e791e0c460f18254bc1db70f659e9eea8f0524883f2cd3ba474b8557f7c3dd3 |
| 11-classes-objects.html | 08aff1288ee69aab2886bcdd4a13bb25cd449c0d3e366718c8e0bebd53b5318b |
| 12-input-output.html | 21a723db80ae50775f0c53c05dc7b4f6bc32d34dc05fb9039d9a788ed3e30880 |
| 13-built-in-functions.html | 12cd7ddad570b3ff9ef03618d44b0aa1520404df6ddbb473f0127dfa2f323f1f |
| 14-neural-nets.html | 9a4823f3b89e485f7e334537e11f0d868662918ff4893ab402faceaad7920409 |
| 15-graphs.html | 0320aafe4f3dc2c19d8aa101ce721720c60190214d490b59429c2cd644c151ad |
| 16-vectordb.html | c9902137f54eaf814bac9f74680c4036099b9166a42121a3228e5f6b5bdd62ae |
| 17-database.html | 1210caac5066aa24875c10ba4d038d0d419df74d3b6c4a6d41e4c811eb4e96dd |
| 18-actors.html | 7980bbe0b45312cb17f50bba1e068584308b4e0137391d37955f1f802ed7177f |
| 19-agent-orchestration.html | 8890f66c9e426892513372ed7e67330d537ed05d5c7ea70715e70c3f96637629 |
| 20-graph-memory.html | 1e2a698b8fa0a103bd13650112ede32653e94d035019796d888e6fa343fe7b6d |
| 21-mcp-server.html | a41424e1d24a79acdf8c1a39835668a383d1aa8c643c0f4464bbafec2561c166 |
| 22-acp.html | 309affbe8ecdb6a11d2fe51b5383d94357775d4f6d21c82b445447f4edffd69a |
| 23-durable-workflows.html | 50a02444036e6ede8439ffbf4814e8551b37a2795ac50a2cfc3fd319c180826c |
| 24-agentic-runs.html | b0c6fd56b74d9390f8add0adfa3a72e4569cb678056e8674bbe54a0bbe2f9dd0 |
| 25-web-ui-hub.html | c28cc0082e02078d2e9befccc927b600e2aaa8c426e8d3fbe5253d70d38e7803 |
| 26-web-ui.html | dfd7910392a6c7869993a0c5735dad6996a5df321e4df0f8c75f498969994048 |
| 27-http-server-html-ui.html | 2eb068781cf1b44e11511102f5e70543751d9bdd8e759eba32b7d26f8dd535f5 |
| 28-browser-javascript-backend.html | 6559517dd9ee42d6452a874ba2e90c223dfaf8770382c742c0c141f0529caf6b |
| 29-rest-api.html | 012457c88a5cb5d77b53185d64c8cdcff78c766487cacc9e65491fc165b848a3 |
| 30-rest-web-client.html | 8d9c2cf8107b37ed95c19576f4d508825b9a69097f81eaf0295b2f1ed4fa9ec3 |
| 31-full-stack-development.html | f8d3ba62ed08a6872c520b249384c3086a8db0d5f74ff919f8d219c7e8e363cc |
| 32-dotnet-interop.html | 893bb95db88dfb736dc2a9e1ccd9eb38b16edc734b08e74526f2b33a07410c84 |
| 33-device-integration.html | bf8228a6ffad96e48654286256bc6647c9d62eb9fd234368d674af65661c3ce3 |
| 34-personal-assistant.html | 5d846dab8257d9b0816c128a00a4c4648bd089c338c4e738726d6de696a23d7d |
| 35-examples.html | 2c83aa6bcf8047e7e86f9be675c26cc173db46c180f974a89183baab5046c5a8 |
| 36-property-testing.html | 85ffb8bb90996092b64efdd57f7f3ece9ea43479b4f7d2b4852c9c530a617b34 |
| 37-grammar.html | 8bc39ce87883f5084a43612fa92e472b3ed01d032eb93edea7c4002dcdeee21f |
| 38-appendix.html | 3251bf9efbd2d77362fb7cc99598dc14e78be1c049c43e660546ff3a75840936 |
| 39-appendix-gpu-billiards.html | e105237ab74c4efd5fb746e31df57f7122b81292ccc97a7a794ea0d915236fec |
