| control | reference x, y, w, h | app (GTK) x, y, w, h | delta | verdict |
|---|---|---|---|---|
| Composer text input | 343, 810.5, 638, 22.5 | 343, 810.7, 638, 22 | +0, +0.2, +0, -0.5 | ok |
| Chip: developer | 343, 844.5, 92, 27.5 | 343, 844, 92, 28 | +0, -0.5, +0, +0.5 | ok |
| Chip: sonnet (mono) | 443, 844.5, 79, 27.5 | 443, 844, 80, 28 | +0, -0.5, +1, +0.5 | FAIL |
| Chip: Ask before edits | 530, 844.5, 127.5, 27.5 | 531, 844, 128, 28 | +1, -0.5, +0.5, +0.5 | FAIL |
| Primary: Send | 951, 843, 30, 30 | 951, 843, 30, 30 | +0, +0, +0, +0 | ok |
| Raised: Pause (size only) | -, -, 63.5, 33 | -, -, 64, 33 | -, -, +0.5, +0 | ok |
| Field: bordered input (size only) | -, -, 355, 34 | -, -, 355, 34 | -, -, +0, +0 | ok |

5 of 7 within tolerance
