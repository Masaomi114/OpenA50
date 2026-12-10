# eqfit

Fits the A50's 5-band EQ (gains, center frequencies, bandwidths, using the same biquad model as `web/js/eq.js`)
to a target curve.

The measurement data is not included. Download from the [AutoEq](https://github.com/jaakkopasanen/AutoEq) repository:

- headphone: `measurements/rtings/data/over-ear/Bruel & Kjaer 5128/ASTRO Gaming A50 (Gen 4 2019).csv` → save as `a50.csv`
- target: `targets/Diffuse field 5128.csv` → e.g. `df.csv`

Note: that measurement was taken with Command Center's STUDIO preset active; `fit.py` subtracts it first.

```
pip install numpy scipy
python fit.py df.csv my-preset
```

The result can be added to OpenA50's preset library by editing `eq-library.json` or by importing an `.astroeq` file.
