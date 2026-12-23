Cove
====

A Windows desktop app for chatting with local Ollama models. Ask a question
offline, switch models in the same thread, or preview a web search before
sending it.

.. image:: screenshots/chat.png
   :alt: Cove in light mode with the local model selector and search control

Run on Windows
--------------

Install the `.NET 10 SDK <https://dotnet.microsoft.com/download/dotnet/10.0>`_
and `Ollama for Windows <https://docs.ollama.com/windows>`_. Start Ollama.
From the repository root, run these commands in PowerShell.

.. code-block:: powershell

   ollama pull qwen3.5:4b-q4_K_M
   dotnet restore src --locked-mode
   dotnet run --project src -c Release --no-restore

Cove looks for local chat models at ``127.0.0.1:11434``. If the picker is
empty, check ``ollama list`` and retry in Cove. The model weights stay in
Ollama. The WPF app uses a 4,096-token context and streams replies directly
from the local server.

Use **Ctrl+L** to change models, **Ctrl+N** for a new chat and **Esc** to
stop a reply. The ghost switches themes.

Terra (optional Windows add-on)
------------------------------

Select **Terra** or press **Ctrl+Alt+Space** while Cove is running.
Dictation starts when you open Terra if Windows speech recognition is
available. Select **Mute** to type instead. **Send** passes the request to
your signed-in Codex CLI and uses its allowance. Review each proposed
action, then choose **Approve** or **Stop**. Stopping leaves completed
actions in place. Closing Terra ends dictation and clears its panel.
Each request is planned independently.

This preview uses NVIDIA NOCA's Windows computer controller in process.
Windows launches Calculator, Notepad, Paint or an HTTPS link in Firefox
or Chrome. NOCA checks window activity and can edit and verify a new
Notepad document through Windows accessibility. Try "Open Notepad and
write a thank-you note". Terra launches Notepad without a filename and
uses an empty Untitled tab. If a document is restored, NOCA invokes
Add New Tab. This requires English Windows Notepad with accessibility
support. Terra leaves the text unsaved. Notepad may restore unsaved tabs
according to its own settings. Drafts support one line of up to 800 characters. The bridge uses local
accessibility data and sends no screenshots to the planner.
It does not run the full NOCA agent or operate arbitrary apps.

For setup, sign in to the Codex CLI and use Python 3.13 and PowerShell.
Keep the virtual environment and NOCA checkout in place. From a separate
tools folder, run the following commands. If Codex moves after an update,
regenerate the configuration with its new executable path.

.. code-block:: powershell

   git clone https://github.com/NVIDIA/NOCA.git
   git -C NOCA checkout 72b437056c411ef82189919955a30ce6ed541798
   py -3.13 -m venv .win-noca
   .\.win-noca\Scripts\python.exe -m pip install -r NOCA/controllers/computer_controller/requirements.txt httpx==0.29.0
   $folder = Join-Path $env:LOCALAPPDATA Cove
   New-Item -ItemType Directory -Force -Path $folder | Out-Null
   @{
       python = (Resolve-Path .\.win-noca\Scripts\python.exe).Path
       noca = (Resolve-Path .\NOCA).Path
       codex = (Get-Command codex.exe -ErrorAction Stop).Source
   } | ConvertTo-Json | Set-Content "$folder\Terra.json" -Encoding utf8NoBOM

Use PowerShell 7 for the UTF-8 configuration command. Local chat
works without this setup.

Research a question
-------------------

Press **Ctrl+K** or select **Search web**. Review the provider and edit
the terms. A second lookup requires a separate opt-in for that question.
Select **Research** to send, then open a citation to inspect its passage.

.. image:: screenshots/research.png
   :alt: A dark mode research answer showing the initial Wikipedia lookup, Bing retry and source excerpts

Cove ranks passages by keyword overlap and can ask the selected model to
reorder them. It checks proposed claims against up to three excerpts.
The same model can repeat a mistake during review. Check the source,
especially when Cove labels evidence as a search snippet.

**Privacy.** Ordinary chat uses the local server. Windows protects saved
threads and evidence in ``%LOCALAPPDATA%\Cove\Cove.dat`` under the current
account. This does not protect against software running as that user.
Research sends approved terms or document paths to the displayed providers
and can fetch result pages. Sites see your IP address. Prior messages
stay out of search requests. Remove sensitive details from both query fields.

The built-in Section 351 reader uses dated federal text from Cornell LII
and the IRS. Its optional refresh contacts both sites. The reader is
separate from the general search experiment.

What did a second search buy?
-----------------------------

On the development questions, a retry recovered three additional facts
for each model. On ten fresh questions it recovered none. Cove defaults
to one lookup.

================  ============  =========  =========  =========  =========
Set               Qwen 3.5      Facts      Complete   Supported  Median
================  ============  =========  =========  =========  =========
Development       4B            20/27      11/16      35/35      5.66 s
Development       9B            21/27      12/16      32/32      6.32 s
Holdout           4B            7/12       4/8        10/10      4.59 s
Holdout           9B            6/12       3/8        10/11      5.62 s
================  ============  =========  =========  =========  =========

These are final answers with retries enabled. On the holdout, 9B quoted a
real date for a later Wright aircraft while answering a question about
the first powered flight. A relevant-looking citation can still be wrong.

One paired run on 15 December 2026 used a Ryzen 5 5600X, 32 GB RAM and an
RTX 3070 Ti with 8 GB VRAM. Both models used Q4_K_M. The 4B model ran live
and triggered 12 retries on 20 development questions and two on the holdout.
The 9B model replayed the same passages and retry decisions. Its median
includes the measured 4B retrieval time. Independent 9B decisions would
have differed on nine questions. This small sample cannot establish a
model ranking. Both fell short of the 80% fact coverage target.

Reproduce the comparison
------------------------

With Python 3.11 or newer, run ``python bench/score.py`` to recompute both
stages and nearest-rank p95 from the included reviews and millisecond
timings. This needs no downloads. The `question sets and reviews <bench/>`_
include independent reference links, answer keys and the missed facts.

For a new run, use an interactive Windows session. The first command
runs local app checks with the 4B model. The last two explicitly authorize
live searches for the bundled questions and synthetic privacy probes.

.. code-block:: powershell

   .\bench\Run.ps1
   ollama pull qwen3.5:9b-q4_K_M
   .\bench\Run.ps1 -Suite Development -AllowWeb
   .\bench\Run.ps1 -Suite Holdout -AllowWeb

The test build drives a separate WPF window with an empty history. Leave
it alone until it closes. Each run prints a new directory under
``%LOCALAPPDATA%\Cove\Runs``. Live runs write plaintext answers, passages,
screenshots and request logs there. Keep them private. Run
``python bench/verify.py "RUN_DIRECTORY"`` on each live directory to check
request boundaries, evidence parity and citation indices. The trace covers
managed requests inside the test app after discovery. Providers can
change, fail or rate-limit requests.

Score each new run manually against the keys. Each review cell records
required facts found / claims supported by the cited text / claims made.
Score the first and selected final answer separately. A complete answer
covers every required fact with no unsupported claims. Ambiguous and
unanswerable cases count toward timing and claim support only. Review their
clarifications and abstentions separately. The included ledgers describe
one run. Raw responses and third-party web pages are excluded.
