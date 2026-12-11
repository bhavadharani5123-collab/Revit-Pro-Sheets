using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Input;
using Autodesk.Revit.DB;
using Pro_Sheets.Commands;
using Pro_Sheets.Models;
using Pro_Sheets.Services;

namespace Pro_Sheets.ViewModels
{
    public class CustomFilenameEditorViewModel : ObservableObject
    {
        private readonly Document _doc;

        private string? _selectedAvailableParameter;
        private FilenameTemplateItem? _currentSelectedParameter;
        private bool _includeProjectInfo;
        private bool _useFieldSeparator = true;
        private string _fieldSeparator = "-";
        private string _customFieldText = string.Empty;
        private string _customSeparatorText = string.Empty;

        public ObservableCollection<string> AvailableParameters { get; } = new();
        public ObservableCollection<FilenameTemplateItem> SelectedParameters { get; } = new();

        public string? SelectedAvailableParameter
        {
            get => _selectedAvailableParameter;
            set => SetProperty(ref _selectedAvailableParameter, value);
        }

        public FilenameTemplateItem? CurrentSelectedParameter
        {
            get => _currentSelectedParameter;
            set => SetProperty(ref _currentSelectedParameter, value);
        }

        public bool IncludeProjectInfo
        {
            get => _includeProjectInfo;
            set
            {
                if (SetProperty(ref _includeProjectInfo, value))
                {
                    LoadAvailableParameters();
                }
            }
        }

        public bool UseFieldSeparator
        {
            get => _useFieldSeparator;
            set => SetProperty(ref _useFieldSeparator, value);
        }

        public string FieldSeparator
        {
            get => _fieldSeparator;
            set => SetProperty(ref _fieldSeparator, value);
        }

        public string CustomFieldText
        {
            get => _customFieldText;
            set => SetProperty(ref _customFieldText, value);
        }

        public string CustomSeparatorText
        {
            get => _customSeparatorText;
            set => SetProperty(ref _customSeparatorText, value);
        }

        public ICommand AddParameterCommand { get; }
        public ICommand RemoveParameterCommand { get; }
        public ICommand AddCustomFieldCommand { get; }
        public ICommand AddCustomSeparatorCommand { get; }
        public ICommand MoveToTopCommand { get; }
        public ICommand MoveUpCommand { get; }
        public ICommand MoveDownCommand { get; }
        public ICommand MoveToBottomCommand { get; }
        public ICommand ResetCommand { get; }

        public CustomFilenameEditorViewModel(Document doc, CustomFilenameTemplate currentTemplate)
        {
            _doc = doc;

            AddParameterCommand       = new RelayCommand(AddParameter);
            RemoveParameterCommand    = new RelayCommand(RemoveParameter);
            AddCustomFieldCommand     = new RelayCommand(AddCustomField);
            AddCustomSeparatorCommand = new RelayCommand(AddCustomSeparator);
            MoveToTopCommand          = new RelayCommand(MoveToTop);
            MoveUpCommand             = new RelayCommand(MoveUp);
            MoveDownCommand           = new RelayCommand(MoveDown);
            MoveToBottomCommand       = new RelayCommand(MoveToBottom);
            ResetCommand              = new RelayCommand(Reset);

            if (currentTemplate != null)
            {
                _includeProjectInfo = currentTemplate.IncludeProjectInfo;
                _useFieldSeparator  = currentTemplate.UseFieldSeparator;
                _fieldSeparator     = currentTemplate.FieldSeparator ?? "-";

                foreach (var item in currentTemplate.SelectedItems)
                {
                    SelectedParameters.Add(new FilenameTemplateItem
                    {
                        Type = item.Type,
                        Name = item.Name
                    });
                }
            }

            LoadAvailableParameters();
        }

        private void LoadAvailableParameters()
        {
            AvailableParameters.Clear();
            var list = FilenameGeneratorService.GetAvailableParameters(_doc, IncludeProjectInfo);
            foreach (var item in list)
            {
                AvailableParameters.Add(item);
            }
        }

        public void AddParameter(object? parameter = null)
        {
            var itemToAdd = (parameter as string) ?? SelectedAvailableParameter;
            if (!string.IsNullOrWhiteSpace(itemToAdd))
            {
                var item = new FilenameTemplateItem
                {
                    Type = FilenameItemType.Parameter,
                    Name = itemToAdd!
                };
                SelectedParameters.Add(item);
                CurrentSelectedParameter = item;
            }
        }

        public void RemoveParameter(object? parameter = null)
        {
            var itemToRemove = (parameter as FilenameTemplateItem) ?? CurrentSelectedParameter;
            if (itemToRemove != null)
            {
                int index = SelectedParameters.IndexOf(itemToRemove);
                SelectedParameters.Remove(itemToRemove);
                if (SelectedParameters.Count > 0)
                {
                    int nextIndex = Math.Min(index, SelectedParameters.Count - 1);
                    CurrentSelectedParameter = SelectedParameters[nextIndex];
                }
                else
                {
                    CurrentSelectedParameter = null;
                }
            }
        }

        private void AddCustomField()
        {
            if (!string.IsNullOrWhiteSpace(CustomFieldText))
            {
                var item = new FilenameTemplateItem
                {
                    Type = FilenameItemType.CustomField,
                    Name = CustomFieldText.Trim()
                };
                SelectedParameters.Add(item);
                CurrentSelectedParameter = item;
                CustomFieldText = string.Empty;
            }
        }

        private void AddCustomSeparator()
        {
            if (!string.IsNullOrWhiteSpace(CustomSeparatorText))
            {
                var item = new FilenameTemplateItem
                {
                    Type = FilenameItemType.CustomSeparator,
                    Name = CustomSeparatorText.Trim()
                };
                SelectedParameters.Add(item);
                CurrentSelectedParameter = item;
                CustomSeparatorText = string.Empty;
            }
        }

        private void MoveToTop()
        {
            if (CurrentSelectedParameter == null) return;
            int oldIndex = SelectedParameters.IndexOf(CurrentSelectedParameter);
            if (oldIndex > 0)
            {
                SelectedParameters.Move(oldIndex, 0);
            }
        }

        private void MoveUp()
        {
            if (CurrentSelectedParameter == null) return;
            int oldIndex = SelectedParameters.IndexOf(CurrentSelectedParameter);
            if (oldIndex > 0)
            {
                SelectedParameters.Move(oldIndex, oldIndex - 1);
            }
        }

        private void MoveDown()
        {
            if (CurrentSelectedParameter == null) return;
            int oldIndex = SelectedParameters.IndexOf(CurrentSelectedParameter);
            if (oldIndex >= 0 && oldIndex < SelectedParameters.Count - 1)
            {
                SelectedParameters.Move(oldIndex, oldIndex + 1);
            }
        }

        private void MoveToBottom()
        {
            if (CurrentSelectedParameter == null) return;
            int oldIndex = SelectedParameters.IndexOf(CurrentSelectedParameter);
            if (oldIndex >= 0 && oldIndex < SelectedParameters.Count - 1)
            {
                SelectedParameters.Move(oldIndex, SelectedParameters.Count - 1);
            }
        }

        private void Reset()
        {
            SelectedParameters.Clear();
            CurrentSelectedParameter = null;
        }

        public CustomFilenameTemplate BuildTemplate()
        {
            var template = new CustomFilenameTemplate
            {
                IncludeProjectInfo = IncludeProjectInfo,
                UseFieldSeparator  = UseFieldSeparator,
                FieldSeparator     = FieldSeparator
            };

            foreach (var item in SelectedParameters)
            {
                template.SelectedItems.Add(new FilenameTemplateItem
                {
                    Type = item.Type,
                    Name = item.Name
                });
            }

            return template;
        }
    }
}
