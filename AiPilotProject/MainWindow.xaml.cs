using iTextSharp.text.pdf;
using iTextSharp.text.pdf.parser;
using LLama;
using LLama.Common;
using LLama.Sampling;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Forms;

namespace AiPilotProject
{
    public partial class MainWindow : Window
    {
        private LLamaWeights _model;
        private LLamaContext _context;

        public MainWindow()
        {
            InitializeComponent();
            InitializeAI();
        }

        private void InitializeAI()
        {
            try
            {
                // Add native DLL folder to search path
                string binFolder = AppDomain.CurrentDomain.BaseDirectory;
                string nativeDllPath = System.IO.Path.Combine(binFolder, "llama.dll");

                if (!File.Exists(nativeDllPath))
                {
                    lblStatus.Text = $"⚠ llama.dll not found";
                    System.Windows.MessageBox.Show($"Copy all DLLs from:\npackages\\LLamaSharp.Backend.Cpu.0.17.0\\runtimes\\win-x64\\native\\\n\nTo:\n{binFolder}", "Missing DLLs");
                    return;
                }

                string modelPath = @"C:\Users\Ahmed Kamal\Desktop\Models\phi-3-mini.gguf";

                if (!File.Exists(modelPath))
                {
                    lblStatus.Text = $"⚠ Model file not found";
                    return;
                }

                lblStatus.Text = "Loading model...";

                var parameters = new ModelParams(modelPath)
                {
                    ContextSize = 2048,
                    GpuLayerCount = 0
                };

                _model = LLamaWeights.LoadFromFile(parameters);
                _context = _model.CreateContext(parameters);
                lblStatus.Text = "✓ AI Model loaded";
            }
            catch (Exception ex)
            {
                lblStatus.Text = $"⚠ AI not loaded";
                System.Windows.MessageBox.Show($"AI Load Error:\n\n{ex.Message}\n\nInner:\n{ex.InnerException?.Message}", "Error");
            }
        }



        private void btnBrowse_Click(object sender, RoutedEventArgs e)
        {
            using (var dialog = new FolderBrowserDialog())
            {
                if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                {
                    txtFolder.Text = dialog.SelectedPath;
                }
            }
        }

        private async void btnProcess_Click(object sender, RoutedEventArgs e)
        {
            string folderPath = txtFolder.Text;
            if (!Directory.Exists(folderPath))
            {
                System.Windows.MessageBox.Show("Invalid folder path!", "Error");
                return;
            }

            txtLog.Text = "";
            lblStatus.Text = "Processing with AI...";

            string outputCsv = System.IO.Path.Combine(folderPath, "output.csv");
            var csvLines = new StringBuilder();
            csvLines.AppendLine("FileName,ProjectCode,DocType,DrawingName,Version,Revision,IssueDate,References");

            var pdfFiles = Directory.GetFiles(folderPath, "*.pdf");
            int count = 0;

            foreach (var file in pdfFiles)
            {
                count++;
                string fileName = System.IO.Path.GetFileNameWithoutExtension(file);
                string[] parts = fileName.Split('-');
                string projectCode = parts.Length > 0 ? parts[0] : "";
                string docType = parts.Length > 1 ? parts[1] : "";

                string fullText = ExtractPdfText(file);
                txtLog.Text += $"[{count}] Extracted {fullText.Length} chars from {fileName}\n";

                var parsed = await ParseWithAI(fullText);
                txtLog.Text += $"    AI returned: {parsed.DrawingName}\n";

                csvLines.AppendLine($"{fileName},{projectCode},{docType}," +
                    $"\"{parsed.DrawingName}\",\"{parsed.Version}\",\"{parsed.Revision}\"," +
                    $"\"{parsed.IssueDate}\",\"{parsed.References}\"");
            }

            File.WriteAllText(outputCsv, csvLines.ToString());
            lblStatus.Text = $"✓ Done! {count} files processed with AI";
            System.Windows.MessageBox.Show($"AI processed {count} files!\n\nSaved to:\n{outputCsv}", "Success");
        }

        string ExtractPdfText(string pdfPath)
        {
            try
            {
                var sb = new StringBuilder();
                using (PdfReader reader = new PdfReader(pdfPath))
                {
                    int pages = Math.Min(2, reader.NumberOfPages);
                    for (int i = 1; i <= pages; i++)
                    {
                        sb.AppendLine(PdfTextExtractor.GetTextFromPage(reader, i));
                    }
                }
                return sb.ToString();
            }
            catch (Exception ex)
            {
                return $"Error reading PDF: {ex.Message}";
            }
        }

        async System.Threading.Tasks.Task<DocumentMetadata> ParseWithAI(string extractedText)
        {
            if (_context == null)
            {
                return new DocumentMetadata
                {
                    DrawingName = extractedText.Split('\n')[0].Trim(),
                    Version = "",
                    Revision = "",
                    IssueDate = "",
                    References = ""
                };
            }

            try
            {
                string prompt = $@"Extract metadata from this drawing text and return ONLY valid JSON:

Text:
{extractedText.Substring(0, Math.Min(1000, extractedText.Length))}

Return JSON format:
{{
  ""drawing_name"": ""..."",
  ""version"": ""..."",
  ""revision"": ""..."",
  ""issue_date"": ""YYYY-MM-DD"",
  ""references"": ""comma separated drawing codes""
}}";

                var executor = new InteractiveExecutor(_context);
                var inferenceParams = new InferenceParams
                {
                    SamplingPipeline = new DefaultSamplingPipeline
                    {
                        Temperature = 0.1f
                    },
                    MaxTokens = 256,
                    AntiPrompts = new List<string> { "\n\n" }
                };

                string response = "";
                await foreach (var text in executor.InferAsync(prompt, inferenceParams))
                {
                    response += text;
                }

                return ParseJsonResponse(response);
            }
            catch
            {
                return new DocumentMetadata
                {
                    DrawingName = "AI parsing failed",
                    Version = "",
                    Revision = "",
                    IssueDate = "",
                    References = ""
                };
            }
        }

        DocumentMetadata ParseJsonResponse(string jsonText)
        {
            var metadata = new DocumentMetadata();

            try
            {
                var lines = jsonText.Split('\n');
                foreach (var line in lines)
                {
                    if (line.Contains("\"drawing_name\""))
                        metadata.DrawingName = ExtractJsonValue(line);
                    else if (line.Contains("\"version\""))
                        metadata.Version = ExtractJsonValue(line);
                    else if (line.Contains("\"revision\""))
                        metadata.Revision = ExtractJsonValue(line);
                    else if (line.Contains("\"issue_date\""))
                        metadata.IssueDate = ExtractJsonValue(line);
                    else if (line.Contains("\"references\""))
                        metadata.References = ExtractJsonValue(line);
                }
            }
            catch { }

            return metadata;
        }

        string ExtractJsonValue(string line)
        {
            var parts = line.Split(':');
            if (parts.Length < 2) return "";
            return parts[1].Trim().Trim('"', ',', ' ');
        }
    }

    class DocumentMetadata
    {
        public string DrawingName { get; set; }
        public string Version { get; set; }
        public string Revision { get; set; }
        public string IssueDate { get; set; }
        public string References { get; set; }
    }
}
