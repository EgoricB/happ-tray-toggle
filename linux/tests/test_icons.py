import unittest

from happtray.icons import FRAME_COUNT, FRAME_MS, pixmaps


class IconTests(unittest.TestCase):
    def test_argb_and_transparency(self):
        for connected in (False, True):
            for frame in range(FRAME_COUNT + 1):
                images = pixmaps(connected, frame)
                self.assertEqual([w for w, _, _ in images], [16, 22, 32, 48])
                for w, h, raw in images:
                    self.assertEqual(w, h)
                    self.assertEqual(len(raw), 4 * w * h)
                    self.assertEqual(raw[:4], bytes(4))
                    center = ((h // 2) * w + w // 2) * 4
                    self.assertEqual(raw[center:center + 4],
                                     bytes((255, 30, 213, 91)) if connected else bytes(4))
                    self.assertEqual(raw[::4], raw[::4][::-1])

    def test_click_compresses_then_emits_a_fading_wave(self):
        self.assertEqual(FRAME_MS * FRAME_COUNT, 480)

        def middle(frame):
            _, _, image = pixmaps(True, frame)[-1]
            return image[24 * 48 * 4:25 * 48 * 4:4]

        self.assertEqual(middle(0)[5], 255)
        self.assertEqual(middle(1)[5], 0)
        self.assertEqual(middle(4)[4:7], bytes((165, 165, 0)))
        self.assertEqual(middle(12)[0:3], bytes((18, 18, 9)))
        self.assertEqual(middle(12)[5], 255)

    def test_invalid_animation_frame(self):
        for frame in (-1, FRAME_COUNT + 1):
            with self.assertRaises(ValueError):
                pixmaps(False, frame)
