# Colours

Tokama has two themes, Light and Night. They use the same names, and every colour on a screen comes from one of them. A stylesheet outside `src/Tokama/Styles/Shared/Tokens/` never holds a colour of its own; a test fails when one does.

Pick a colour by what it is for, not by how it looks: an error is `--color-danger` in both themes, even though the two reds differ.

![The colours of the Light theme](colours-light.svg)

![The colours of the Night theme](colours-dark.svg)

## The values as text

| Name | Light | Night | Used for |
|---|---|---|---|
| `--color-bg` | `#F4F6FA` | `#0B0F17` | The page itself |
| `--color-surface` | `#FFFFFF` | `#121826` | Cards, panels and text fields |
| `--color-surface-2` | `#EEF2F8` | `#182032` | A control on a panel, and the phone tab bar |
| `--color-selected` | `#E3EBFF` | `#1B2740` | The chosen item: a nav link, a tab, a choice |
| `--color-border` | `#DCE2EA` | `#222B3A` | Hairlines between rows and around cards |
| `--color-border-strong` | `#8793A3` | `#3A475C` | Outlines of buttons and chips |
| `--color-border-control` | `#788494` | `#62718A` | Outlines of fields, checkboxes and choices |
| `--color-text` | `#0B0F17` | `#E6EDF3` | Titles and body text |
| `--color-text-secondary` | `#2F3B4D` | `#C3CCD6` | Longer text under a title |
| `--color-text-muted` | `#566273` | `#8A95A3` | Help text and the small line under a row |
| `--color-link` | `#1A4FE0` | `#7FB2FF` | Links, and the icon of a plain notice |
| `--color-link-hover` | `#0A2590` | `#B7D2FF` | A link under the pointer |
| `--color-focus` | `#1A4FE0` | `#7FB2FF` | The ring around the element that has the focus |
| `--color-brand` | `#1F5BFF` | `#1F5BFF` | The one filled button on a page |
| `--color-brand-hover` | `#1A4FE0` | `#1A4FE0` | That button under the pointer |
| `--color-on-brand` | `#FFFFFF` | `#FFFFFF` | Text on the brand colour |
| `--color-accent` | `#1F5BFF` | `#5C8CFF` | The outline of a selected item |
| `--color-flame` | `#FF6B1A` | `#FF6B1A` | Rank numbers, the highlighter, the unread dot |
| `--color-flame-text` | `#B93C0A` | `#FF7A30` | Flame when it is text |
| `--color-ok` | `#156B3E` | `#4CC38A` | It worked |
| `--color-warn` | `#8A5300` | `#F5B544` | Look at this |
| `--color-danger` | `#B42318` | `#F0877C` | It failed, or this removes something |
| `--color-verified` | `#0A6B6B` | `#2DD4D4` | A checked quote: its line and the “Matched” chip |
| `--color-verified-wash` | `rgba(20, 200, 200, 0.14)` | `rgba(20, 200, 200, 0.16)` | Behind a checked quote |
| `--color-glow-brand` | `rgba(31, 91, 255, 0.10)` | `rgba(31, 91, 255, 0.22)` | Soft blue light at the top of a page |
| `--color-glow-flame` | `rgba(255, 107, 26, 0.09)` | `rgba(255, 107, 26, 0.10)` | Soft orange light at its side |

## Change a colour, or add a theme

- A colour: edit its line in `src/Tokama/Styles/Shared/Tokens/Themes/light.css` or `dark.css`. Nothing else changes.
- A theme: add one file beside them that sets every name above. It appears on the Appearance menu by itself.
- Text must stay readable: 4.5 to 1 against its ground, 3 to 1 for the outline of a control.
- Then run the tests. `ColoursPageTests` fails and says how to write this page and its two pictures again. Never edit them by hand.

A few colours are made from these and are not listed: the wash behind a message is its colour at 10 to 12 %, and a hover is the text colour at 7 % (`tokens.css`). The logo and the mascot keep their own colours in every theme. They are not covered by the license.
