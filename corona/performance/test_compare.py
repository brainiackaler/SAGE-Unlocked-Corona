import tempfile
import unittest
from pathlib import Path

from compare import read_trace, interval, compare


class TraceTests(unittest.TestCase):
    def read(self, data):
        with tempfile.TemporaryDirectory() as folder:
            p = Path(folder) / "pace.csv"
            p.write_text(data, encoding="utf-8-sig")
            return read_trace(p)

    def test_normal(self):
        a = self.read("ms,logic\n0,0\n10,1\n20,1\n30,2\n40,2\n50,3\n60,0\n")
        b = self.read("ms,logic\n100,1\n105,1\n110,2\n115,2\n120,3\n")
        result = compare(a, b, 1, 3)
        self.assertEqual(result["before"]["all"]["presentations"], 4)
        self.assertEqual(result["before"]["all"]["p99_ms"], 10)
        self.assertEqual(result["before"]["ticks_per_second"], 50)
        self.assertEqual(result["fps_change_pct"]["all"], 100)
        self.assertEqual(result["before"]["all"], result["before"]["excluding_holds"])

    def test_hold_and_real_hitch(self):
        trace = self.read("ms,logic\n0,1\n100,1\n200,1\n300,1\n1100,2\n1200,4\n")
        r = interval(trace, 1, 4)
        self.assertEqual(r["all"]["presentations"], 5)
        self.assertEqual(r["held_groups"], 1)
        self.assertEqual(r["all"]["over_16.667_ms"], 5)
        self.assertEqual(r["held_seconds"], 0.3)
        self.assertEqual(r["excluding_holds"]["max_ms"], 800)
        self.assertEqual(r["unobserved_ticks"], 1)
        self.assertEqual(r["all"]["seconds"], 1.2)
        self.assertEqual(r["excluding_holds"]["seconds"], 0.9)
        for pair in [(0, 1), (3, 4), (1, 5), (1, 1)]:
            with self.assertRaises(ValueError):
                interval(trace, *pair)

    def test_absolute_clock_and_thresholds(self):
        # A large counter origin must not turn an exact boundary into a spike.
        trace = self.read("ms,logic\n37123456.100,1\n37123472.767,2\n"
                          "37123506.100,3\n37123522.768,4\n37123556.102,5\n")
        result = interval(trace, 1, 5)["all"]
        self.assertEqual(result["over_16.667_ms"], 3)
        self.assertEqual(result["over_33.333_ms"], 1)

    def test_reject_bad_trace(self):
        for data in ("", "0,0\n1,0", "1,1\n2,0\n3,1", "2,1\n1,2", "0,1\n1,-1",
                     "0,2\n1,1", "0,1\ninf,2", "0,1\nnan,2", "0,1\n", "0,1\n2,"):
            with self.subTest(data=data), self.assertRaises(ValueError):
                self.read("ms,logic\n" + data)
        with self.assertRaises(ValueError):
            self.read("time,frame\n0,1\n5,2")
        with self.assertRaises(ValueError):
            self.read("ms,logic,ms\n0,1,50\n5,2,51")
        with self.assertRaises(ValueError):
            self.read("ms,logic\n0,1,2\n5,2,3")


if __name__ == "__main__":
    unittest.main()
