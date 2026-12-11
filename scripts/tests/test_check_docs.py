import importlib.util
from pathlib import Path
import unittest

SCRIPT = Path(__file__).resolve().parents[1] / 'check_docs.py'
spec = importlib.util.spec_from_file_location('check_docs', SCRIPT)
check_docs = importlib.util.module_from_spec(spec)
spec.loader.exec_module(check_docs)


def messages(text):
    return [message for _, message in check_docs.check_page(text)]


class CheckDocsTests(unittest.TestCase):
    def test_conforming_page_passes(self):
        page = (
            '# Consumers\n\n'
            'A consumer implements `IConsumer<T>`.\n\n'
            '- one\n'
            '    - nested\n\n'
            '```csharp\n'
            'class A : IConsumer<B> { }\n'
            '```\n\n'
            '> [!NOTE]\n'
            '> See [the guide](guide.md).\n'
        )
        self.assertEqual([], messages(page))

    def test_reports_each_broken_convention(self):
        self.assertEqual(['code block without a language'], messages('```\ncode\n```\n'))
        self.assertEqual(['nested list item not indented by a multiple of four spaces'], messages('- one\n  - two\n'))
        self.assertEqual(['list without a blank line before it'], messages('Text\n- item\n'))
        self.assertEqual(['generic type outside inline code'], messages('Implement IConsumer<T> here.\n'))
        self.assertEqual(['generic type outside inline code'], messages('Return Task<ConsumeContext<Order?>> here.\n'))
        self.assertEqual(['generic type outside inline code'], messages('| QueueTags | IDictionary<string, string> |\n'))
        self.assertEqual(['unexpanded symbolic link; clone with git config core.symlinks true'],
                         messages('../../../docs/migration/redis.md'))

    def test_code_blocks_and_tables_with_code_generics_pass(self):
        self.assertEqual([], messages('```csharp\n- x\n  - y\nIConsumer<T>\n```\n'))
        self.assertEqual([], messages('| a | b |\n|---|---|\n| x | `IDictionary<string, string>` |\n'))


if __name__ == '__main__':
    unittest.main()
