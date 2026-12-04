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
| index.html | 85a9f1434a043b446a214baae0f2d63fef3c0a8dd17f440f7565af72f7b6bcd3 |
| learn.html | edb90ee204f2fc1b87006c050cb13fa69f2087d103db6e52b4232ccd1b080cde |
| 01-introduction.html | 32207428b5465663110c0153c91a33256caa681ed0a281100b55007a1ee06d71 |
| 02-tools.html | db6ab92f34edf620b229c3aa051e83345ce2cb1b901752e9ade23630d4d0030d |
| 03-lexical-structure.html | f5a2a7d7441dd9a820c4e7a99852fbec627890804f561c016c75f82084384eb1 |
| 04-data-types.html | b95bbf979b8b51373efbc5421e8631434e2181ebb27ce1b425bb92890b4efe36 |
| 05-variables.html | 2d13b052320c8c7bf583b9dd928e21018a188410282ab9def8c7e6d40c7a4330 |
| 06-arrays.html | 7e75de0a174566267409f963566b9e4d0b4edea5da66d6df30234548fc30fdc4 |
| 07-expressions.html | fc4af0ee9dec1ba94d8f4f581d0a6eb34ff9493a9e2dc8b415619735507b0c64 |
| 08-control-structures.html | f0c33350153802c4353d550ed94c4ea8d9f24826c994553bdd5dbabe6c5d7180 |
| 09-functions.html | 310fea8f60aef34840d2c15349ef54b4cc142e651529cb2d223d725a4c9a1482 |
| 10-prompts.html | b4e5a8096d264992217380bf576188d204c54f830f22cb73d1f0825988e13877 |
| 11-classes-objects.html | 8d0f9d15ea51bf592410c6955d83116bd536864776a54f3b1077924dcb7c1966 |
| 12-input-output.html | eb638bbffdf9426916160c06c7a08556df70cc394005380e51ab4ced71586a1f |
| 13-built-in-functions.html | ebe9d3e2ebc32ca086cf442c9ae5dd9c1955bbe294ca83cf757d239f006ae111 |
| 14-neural-nets.html | 9ab68d5c27c9619e06d609cd47aa16b91e4e1a1ad2c0c468ba74927d6ba8c9bb |
| 15-graphs.html | dd3497713f451e46598f47aae70bb6256c5e3de8fbb37f7dcbf459fd0734a61a |
| 16-vectordb.html | 7c30868b7f3e9cb2c3fc1895aae0a28f776607c34235a62947b3c889ba545e65 |
| 17-database.html | cb5bd5b7668c0d9335bb6109551b855329dcf215561a9e46f1938e9deb07c0a2 |
| 18-actors.html | a45a8badc9c6bd7171e077923635e1ab09810e134ee9ea2c9030b1534f19dbc6 |
| 19-agent-orchestration.html | 7c1351a2a346901762f21b9302d1482016fe8c0cd988f11531d9bc7d9945061e |
| 20-graph-memory.html | 8eff78cf5556c253e625fbad4a4b2c7cfbb5f7c76ab5a685437556187fbb36de |
| 21-mcp-server.html | 43a67327404e4da8b64fabc624d12dccfffec65dea759af6ce80fc9c945002de |
| 22-acp.html | df7cf4ae2c1878c56965df58d1672fff10deec1f8aa607bf4d60d2b9651673cc |
| 23-durable-workflows.html | fc2f459e4d54047d6668fbf4636fdd1a226503f78802d295302f142ac13b190c |
| 24-agentic-runs.html | c33c8e6edb8825c8a5eb0d1739b539c655d253f6b9cdc2c8b49e950134c84d63 |
| 25-web-ui-hub.html | 91a4029fdd606af9eb4969bfa74e766ea6b4b9b1a8e0fb8f87b5670241301d7b |
| 26-web-ui.html | 189d11a9ec4536a32855c44f445445d6fb8ec5f14379b3601f26e363bc7af3e8 |
| 27-http-server-html-ui.html | ad1c1b534c9231b6e36f013e0018bab304250c35ec1e2b01fa2f3a3b981ccfd4 |
| 28-browser-javascript-backend.html | cafd53c53ac481e1d08d9b21f2a050c5d106ad77d8e7c5433a7354089d4ee6e4 |
| 29-rest-api.html | a0c7299b898ce13c368d2c6f0c3372449a8b59968c4a01a61e7c29214f198ca0 |
| 30-rest-web-client.html | 03a87690aa0bbd44590994a1032c4a8a64f4b5440d47ef88a4fd12940556c5e0 |
| 31-full-stack-development.html | bfc0321768f051d42b3a0cba97978025328212be8b66ff010ba8c6afd94c17e3 |
| 32-dotnet-interop.html | 7914bdb11aa5bc73a91adb0813181094f7a9dc8c729b62f12ede184ce1f1e0a5 |
| 33-device-integration.html | 14690a48791110d2774eba8a38b99eba8e3dfff3d4bac5001a9b54c3a5882748 |
| 34-personal-assistant.html | c6a4d3d4607eb30c00183841058647cfed4e156b9f1bd1f2ab6a73085417d39c |
| 35-examples.html | 1c10abfbfa838edb58d84a0a91c0b5c2a5d07f976d64d885716de740ec1b3cc1 |
| 36-property-testing.html | 3b07970fd7ad69c9df036e12c140957acf75a213152e1a30a1bf5d3d6b7fe393 |
| 37-grammar.html | 762aa0e2ccc540ee60bf763f4e98e741c68fbd06b046deee291a257b39c617fa |
| 38-appendix.html | 5961f6349fe4d469edb76b2fc2ad9e2f88970a7429ac5ab34fa3916961eb9da3 |
| 39-appendix-gpu-billiards.html | 880cda47077f0219c07b43993f63edc3061b0debc581228f9bce54f4e303e505 |
