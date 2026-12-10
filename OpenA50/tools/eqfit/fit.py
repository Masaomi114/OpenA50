"""把 A50 Gen4（RTINGS / B&K 5128，测量时开着 ACC 的 STUDIO）拟合到扩散场目标。
滤波器模型和 web/js/eq.js 一致：48 kHz 双二阶；第 1/5 段搁架（Q=0.707），2–4 段峰值（Q = 4096/带宽值 = 1/倍数）。
用法：python fit.py <目标 csv> <名称>
"""
import csv, itertools, sys
import numpy as np
from scipy.optimize import differential_evolution, minimize

FS = 48000


def load(f):
    rows = list(csv.reader(open(f)))[1:]
    a = np.array([[float(x) for x in r[:2]] for r in rows])
    return a[:, 0], a[:, 1]


def coeffs(kind, f0, gain, q):
    A = 10 ** (gain / 40)
    w0 = 2 * np.pi * f0 / FS
    c, s = np.cos(w0), np.sin(w0)
    if kind == 'peak':
        al = s / (2 * q)
        return [1 + al * A, -2 * c, 1 - al * A, 1 + al / A, -2 * c, 1 - al / A]
    al = s / 2 * np.sqrt(2)
    k = 2 * np.sqrt(A) * al
    if kind == 'low':
        return [A * ((A + 1) - (A - 1) * c + k), 2 * A * ((A - 1) - (A + 1) * c), A * ((A + 1) - (A - 1) * c - k),
                (A + 1) + (A - 1) * c + k, -2 * ((A - 1) + (A + 1) * c), (A + 1) + (A - 1) * c - k]
    return [A * ((A + 1) + (A - 1) * c + k), -2 * A * ((A - 1) + (A + 1) * c), A * ((A + 1) + (A - 1) * c - k),
            (A + 1) - (A - 1) * c + k, 2 * ((A - 1) - (A + 1) * c), (A + 1) - (A - 1) * c - k]


def mag(cf, f):
    b0, b1, b2, a0, a1, a2 = cf
    z = np.exp(-1j * 2 * np.pi * f / FS)
    return 20 * np.log10(np.abs((b0 + b1 * z + b2 * z * z) / (a0 + a1 * z + a2 * z * z)))


def response(f, gains, hz, ratio):
    kinds = ['low', 'peak', 'peak', 'peak', 'high']
    return sum(mag(coeffs(kinds[i], hz[i], gains[i], 1 / ratio[i] if kinds[i] == 'peak' else 0), f) for i in range(5))


f, meas = load('a50.csv')
tf, tgt = load(sys.argv[1])
tgt = np.interp(np.log(f), np.log(tf), tgt)

# 测量时开着 ACC 的 STUDIO：0/0/0/+5/+7 @ 95/419/783/3499/6100，倍数 _/1/2/1/_
studio = response(f, [0, 0, 0, 5, 7], [95, 419, 783, 3499, 6100], [0, 1, 2, 1, 0])
raw = meas - studio  # 耳机本身（EQ 全平）

# 权重：30 Hz–10 kHz 为主；10 kHz 以上个体差异大、测量也不可靠，只给一点权重
w = np.where((f >= 30) & (f <= 10000), 1.0, 0.0) + np.where((f > 10000) & (f <= 16000), 0.25, 0) + np.where((f >= 20) & (f < 30), 0.3, 0)


def err(gains, hz, ratio):
    d = raw + response(f, gains, hz, ratio) - tgt
    off = np.sum(w * d) / np.sum(w)  # 整体音量不重要
    return np.sqrt(np.sum(w * (d - off) ** 2) / np.sum(w))


# 参数：g1..g5, log f1..f5, ratio2..4
lo = [-7] * 5 + list(np.log([80, 150, 400, 1500, 4000])) + [0.1] * 3
hi = [7] * 5 + list(np.log([400, 1500, 6000, 10000, 15000])) + [3.0] * 3


def unpack(x):
    return list(x[:5]), list(np.exp(x[5:10])), [0, *x[10:13], 0]


obj = lambda x: err(*unpack(x))
res = differential_evolution(obj, list(zip(lo, hi)), seed=1, maxiter=400, popsize=30, tol=1e-8, polish=True)
g, hz, ratio = unpack(res.x)
print('连续解', [round(v, 2) for v in g], [round(v) for v in hz], [round(v, 2) for v in ratio], 'RMS', round(res.fun, 2))

# 增益只能取整数：在四舍五入附近 ±1 里挑，再细调频点和带宽
best = None
base = [int(np.round(v)) for v in g]
for dg in itertools.product([-1, 0, 1], repeat=5):
    gi = [int(np.clip(b + d, -7, 7)) for b, d in zip(base, dg)]
    def o2(y):
        return err(gi, list(np.exp(y[:5])), [0, *y[5:8], 0])
    y0 = np.concatenate([res.x[5:10], res.x[10:13]])
    r = minimize(o2, y0, method='L-BFGS-B', bounds=list(zip(lo[5:], hi[5:])))
    if best is None or r.fun < best[0]:
        best = (r.fun, gi, r.x)
rms, gi, y = best
hz = [int(round(v)) for v in np.exp(y[:5])]
ratio = [0, *[round(v, 2) for v in y[5:8]], 0]
print('整数解', gi, hz, ratio, 'RMS', round(rms, 2))

none = err([0] * 5, [95, 406, 783, 3901, 6339], [0, 2, 2, 2, 0])
st = err([0, 0, 0, 5, 7], [95, 419, 783, 3499, 6100], [0, 1, 2, 1, 0])
print(f'对比 RMS：EQ 全平 {none:.2f} dB，ACC STUDIO {st:.2f} dB，拟合 {rms:.2f} dB')

fit = raw + response(f, gi, hz, ratio)
d = fit - tgt
off = np.sum(w * d) / np.sum(w)
d0 = raw - tgt
off0 = np.sum(w * d0) / np.sum(w)
print(' 频率   原始偏差  调后偏差')
for fr in [30, 60, 100, 200, 400, 700, 1000, 1500, 2000, 3000, 4000, 5000, 6000, 7000, 8000, 10000, 12000]:
    i = np.argmin(abs(f - fr))
    print(f'{fr:6d} {d0[i] - off0:8.1f} {d[i] - off:8.1f}')

np.savetxt(f'out_{sys.argv[2]}.csv', np.c_[f, raw - off0, fit - off, tgt], delimiter=',', header='f,raw,fit,target', comments='')
print('BW raw', [int(round(r * 4096)) for r in ratio])
