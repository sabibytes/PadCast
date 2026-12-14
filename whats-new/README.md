# "What's new" notes

After an update, PadCast shows `whats-new/<version>.md` once (e.g. `0.4.0.md` for v0.4.0).
The same file becomes the text of the GitHub release, so you only write it once.

## How to write one

1. Copy the last notes file and rename it to the new version, e.g. `0.4.0.md`.
2. Write in normal Markdown. Supported:
   - `#`, `##`, `###` headings
   - paragraphs, `**bold**`, `*italic*`, `` `code` ``, `[links](https://…)`
   - `- ` bullet lists and `1. ` numbered lists
   - `> ` a highlighted tip box
   - `---` a divider line
   - `<!-- comments -->` (not shown)
3. Screenshots: put the image in `whats-new/images/` and add it **on its own line**:

   ```markdown
   ![The new pop-out window](images/0.4.0-popout.png)
   ```

   The text in `[...]` is shown as a caption under the picture. PNG, JPG and GIF work.
   Tip: take screenshots at 100–150 % scaling and crop them; they are shown up to 420 px high.
4. Commit, then create the release tag as usual. The app embeds the notes and pictures, and
   the release workflow uses the file as the release text (with image links pointing to GitHub).

No notes file for a version? Then PadCast simply shows nothing after that update.
